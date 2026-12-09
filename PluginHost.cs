using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using PaintClone.PluginSdk;

namespace PaintClone
{
    internal static class PluginHost
    {
        public const int ApiVersion = 1;
        static readonly Regex PluginId = new(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant);
        static readonly Regex EffectId = new(@"^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant);
        static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
        static readonly string UserRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PaintClone", "Plugins");

        public static string Root { get; private set; } = UserRoot;
        public static bool UsePreferences { get; private set; } = true;
        public static string CatalogError { get; private set; }
        public static IReadOnlyList<Package> Packages { get; private set; } = Array.Empty<Package>();
        static string launchPath;
        static bool launchDisabled;
        static IReadOnlySet<string> launchEnabled;
        public static IEnumerable<Effect> Effects => Packages.SelectMany(p => p.Effects);
        static string Preferences => Path.Combine(Root, "enabled.json");

        public static bool IsEffectKey(string key)
        {
            if (key == null || key.Length > 161) return false;
            int slash = key.IndexOf('/');
            return slash > 0 && slash <= 96 && key.Length - slash - 1 <= 64 &&
                PluginId.IsMatch(key.Substring(0, slash)) && EffectId.IsMatch(key.Substring(slash + 1));
        }

        internal sealed record Manifest(string Id, string Name, string Version, int ApiVersion, string Assembly,
            string EntryType, string Description);

        internal sealed class Package
        {
            public readonly string Folder;
            public Manifest Manifest;
            public bool Enabled;
            public string Status = "Disabled";
            public Effect[] Effects = Array.Empty<Effect>();
            internal AssemblyLoadContext Context;
            string renderError;
            public string RenderError { get => Volatile.Read(ref renderError); set => Volatile.Write(ref renderError, value); }

            public Package(string folder) => Folder = folder;
        }

        public static void Load(string path, bool noPlugins, IReadOnlySet<string> sessionEnabled)
        {
            launchPath = path;
            launchDisabled = noPlugins;
            launchEnabled = sessionEnabled;
            var previous = Packages;
            Root = path == null ? UserRoot : Path.GetFullPath(path);
            UsePreferences = path == null && !noPlugins;
            var enabled = new HashSet<string>(sessionEnabled, StringComparer.Ordinal);
            var packages = new List<Package>();
            CatalogError = null;
            try
            {
                if (UsePreferences) enabled.UnionWith(ReadEnabled());
            }
            catch (Exception error)
            {
                CatalogError = "Could not read enabled.json. " + error.Message;
            }
            try
            {
                if (Directory.Exists(Root))
                {
                    RequireUnlinkedDirectory(Root);
                    foreach (var folder in Directory.EnumerateDirectories(Root).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        string manifest = Path.Combine(folder, "plugin.json");
                        var package = new Package(folder);
                        try
                        {
                            RequireUnlinkedDirectory(folder);
                            if (!File.Exists(manifest)) continue;
                            package.Manifest = ReadJson<Manifest>(manifest);
                            Validate(package.Manifest);
                            package.Enabled = !noPlugins && enabled.Contains(package.Manifest.Id);
                        }
                        catch (Exception error)
                        {
                            package.Status = "Invalid package. " + error.Message;
                        }
                        packages.Add(package);
                    }
                }
            }
            catch (Exception error)
            {
                CatalogError = "Could not scan the plugin folder. " + error.Message;
            }
            var valid = packages.Where(p => p.Manifest != null && p.Status == "Disabled").GroupBy(p => p.Manifest.Id);
            foreach (var group in valid)
            {
                if (group.Skip(1).Any())
                {
                    foreach (var package in group)
                    {
                        package.Enabled = false;
                        package.Status = "Duplicate plugin ID. Keep one package with ID " + group.Key + ".";
                    }
                    continue;
                }
                var entry = group.First();
                if (entry.Enabled) LoadPackage(entry);
            }
            Packages = packages.AsReadOnly();
            foreach (var package in previous) package.Context?.Unload();
        }

        public static void Refresh() => Load(launchPath, launchDisabled, launchEnabled ?? new HashSet<string>());

        internal static Manifest InspectFolder(string folder)
        {
            RequireUnlinkedDirectory(folder);
            var manifest = ReadJson<Manifest>(Path.Combine(folder, "plugin.json"));
            Validate(manifest);
            if (!File.Exists(Path.Combine(folder, manifest.Assembly))) throw new InvalidDataException("The plugin DLL is missing.");
            CheckedPackageFile(folder, Path.Combine(folder, manifest.Assembly));
            return manifest;
        }

        internal static void InstallFolder(string folder, Manifest manifest)
        {
            if (!UsePreferences) throw new InvalidOperationException("Open GMPDT normally to install plugins.");
            if (InspectFolder(folder) != manifest) throw new InvalidDataException("The manifest changed. Drop the folder again.");
            if (Packages.Any(package => package.Manifest?.Id == manifest.Id))
                throw new IOException("A package with this ID is already installed.");
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(Root);
            RequireUnlinkedDirectory(Root);
            string destination = Path.Combine(Root, manifest.Id);
            if (Directory.Exists(destination)) throw new IOException("The plugin folder already exists.");
            if (Root.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Drop one plugin package folder.");
            string staging = Path.Combine(Root, ".install-" + Guid.NewGuid().ToString("N"));
            int files = 0;
            long bytes = 0;
            try
            {
                Copy(new DirectoryInfo(folder), staging, 0);
                if (InspectFolder(staging) != manifest) throw new InvalidDataException("The package changed while copying.");
                Directory.Move(staging, destination);
                SaveEnabled(new[] { manifest.Id }, new[] { manifest.Id });
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }

            void Copy(DirectoryInfo source, string target, int depth)
            {
                if (depth > 24 || (source.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Plugin packages cannot contain links or deeply nested folders.");
                Directory.CreateDirectory(target);
                foreach (var entry in source.EnumerateFileSystemInfos())
                {
                    if (++files > 2048 || (entry.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Plugin package contains links or too many entries.");
                    string path = Path.Combine(target, entry.Name);
                    if (entry is DirectoryInfo nested) Copy(nested, path, depth + 1);
                    else if (entry is FileInfo file)
                    {
                        bytes += file.Length;
                        if (bytes > 512L * 1024 * 1024) throw new InvalidDataException("Plugin package exceeds 512 MB.");
                        file.CopyTo(path);
                    }
                }
            }
        }

        public static HashSet<string> ReadEnabled()
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (!Directory.Exists(Root)) return result;
            RequireUnlinkedDirectory(Root);
            if (File.Exists(Preferences))
                result.UnionWith((ReadJson<string[]>(Preferences) ?? Array.Empty<string>())
                    .Where(id => id != null && id.Length <= 96 && PluginId.IsMatch(id)));
            return result;
        }

        public static void SaveEnabled(IEnumerable<string> displayedIds, IEnumerable<string> checkedIds)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            try { ids = ReadEnabled(); }
            catch (JsonException) { }
            catch (InvalidDataException) { }
            ids.ExceptWith(displayedIds);
            ids.UnionWith(checkedIds);
            Directory.CreateDirectory(Root);
            RequireUnlinkedDirectory(Root);
            string temp = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(ids.OrderBy(id => id, StringComparer.Ordinal), Json));
                File.Move(temp, Preferences, overwrite: true);
            }
            finally { File.Delete(temp); }
        }

        static void RequireUnlinkedDirectory(string path)
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new InvalidDataException("Plugin directories must not be linked.");
        }

        static void RequireUnlinkedFile(string path)
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                throw new InvalidDataException("Plugin files must not be linked or special entries.");
        }

        internal static string CheckedPackageFile(string folder, string candidate)
        {
            string root = Path.GetFullPath(folder);
            string path = Path.GetFullPath(candidate);
            string relative = Path.GetRelativePath(root, path);
            var parts = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
            if (Path.IsPathRooted(relative) || parts.Any(part => part == "." || part == ".." || part.Length == 0))
                throw new InvalidDataException("Plugin files must stay inside their package folder.");

            RequireUnlinkedDirectory(root);
            string current = root;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                current = Path.Combine(current, parts[i]);
                RequireUnlinkedDirectory(current);
            }
            RequireUnlinkedFile(path);
            return path;
        }

        static T ReadJson<T>(string path)
        {
            RequireUnlinkedFile(path);
            using var file = File.OpenRead(path);
            long length = file.Length;
            if (length > 64 * 1024) throw new InvalidDataException("Plugin JSON exceeds 64 KB.");
            // Keep actual reads within the same cap even if the source grows during a read.
            var bytes = new byte[(int)length];
            file.ReadExactly(bytes);
            if (file.ReadByte() != -1) throw new InvalidDataException("Plugin JSON changed while reading.");
            using var snapshot = new MemoryStream(bytes, writable: false);
            return JsonSerializer.Deserialize<T>(snapshot, Json);
        }

        static bool TextFits(string value, int limit) =>
            !string.IsNullOrWhiteSpace(value) && value.Length <= limit && !value.Any(char.IsControl);

        static void Validate(Manifest manifest)
        {
            if (manifest == null || !TextFits(manifest.Id, 96) || !PluginId.IsMatch(manifest.Id) ||
                !TextFits(manifest.Name, 80) || !TextFits(manifest.Version, 32) ||
                !TextFits(manifest.EntryType, 240) || !TextFits(manifest.Assembly, 96) ||
                manifest.Assembly.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !manifest.Assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected an id, name, version, DLL filename and fully qualified entryType.");
            if (manifest.ApiVersion != ApiVersion)
                throw new InvalidDataException($"This package requests API {manifest.ApiVersion}. This editor supports API {ApiVersion}.");
        }

        static void LoadPackage(Package package)
        {
            var manifest = package.Manifest;
            try
            {
                string path = Path.Combine(package.Folder, manifest.Assembly);
                if (!File.Exists(path)) throw new FileNotFoundException("Entry DLL is missing: " + manifest.Assembly);
                path = CheckedPackageFile(package.Folder, path);
                var context = new PackageLoadContext(path);
                package.Context = context;
                var assembly = context.LoadManagedFile(path);
                var type = assembly.GetType(manifest.EntryType, throwOnError: true);
                if (!type.IsPublic || type.IsAbstract || !typeof(IPaintClonePlugin).IsAssignableFrom(type))
                    throw new InvalidDataException("The entry type must be a public class implementing IPaintClonePlugin.");
                var plugin = (IPaintClonePlugin)Activator.CreateInstance(type);
                var registrar = new Registrar(package);
                plugin.Register(registrar);
                package.Effects = registrar.Finish();
                package.Status = "Loaded";
            }
            catch (Exception error)
            {
                package.Context?.Unload();
                package.Context = null;
                package.Status = "Load failed. " + error.GetBaseException().Message;
            }
        }

        sealed class Registrar : IPluginRegistrar
        {
            readonly Package package;
            readonly List<Effect> entries = new();
            bool finished;

            public Registrar(Package package) => this.package = package;

            public Effect[] Finish()
            {
                finished = true;
                if (entries.Count == 0) throw new InvalidDataException("The plugin registered no effects.");
                return entries.ToArray();
            }

            public void AddEffect(EffectDefinition definition, EffectRenderer render)
            {
                if (finished) throw new InvalidOperationException("Registration has ended.");
                if (definition == null || render == null || !TextFits(definition.Id, 64) || !EffectId.IsMatch(definition.Id) ||
                    !TextFits(definition.Name, 80) || !TextFits(definition.Category, 48) || definition.Category.Contains('/') ||
                    !TextFits(definition.Description, 500) || !Enum.IsDefined(definition.Kind) ||
                    definition.Parameters == null || definition.Parameters.Count > 12)
                    throw new InvalidDataException("An effect requires a local ID, name, category, description and up to 12 parameters.");
                string id = package.Manifest.Id + "/" + definition.Id;
                if (entries.Count >= 64 || entries.Any(effect => effect.PluginEffectId == id))
                    throw new InvalidDataException("Duplicate effect ID or more than 64 effects: " + id);
                var parameters = definition.Parameters.Select(ToParameter).ToArray();
                if (parameters.Select(parameter => parameter.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != parameters.Length)
                    throw new InvalidDataException("Effect parameter names must be unique: " + id);
                entries.Add(new Effect
                {
                    Name = definition.Name, Cat = definition.Category, Ps = parameters, PluginEffectId = id,
                    PluginPackageId = package.Manifest.Id, Description = definition.Description,
                    PluginKind = definition.Kind == EffectKind.Generator ? "generator" : "filter",
                    SupportsLiveLayers = definition.SupportsLiveLayers,
                    Run = (source, width, height, values) =>
                    {
                        var cancellation = Fx.RenderCancellation;
                        try
                        {
                            cancellation.ThrowIfCancellationRequested();
                            var output = new int[source.Length];
                            render(new RenderContext(width, height, source, values, cancellation), output);
                            cancellation.ThrowIfCancellationRequested();
                            return output;
                        }
                        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
                        catch (Exception error)
                        {
                            string message = id + ": " + error.GetBaseException().Message;
                            package.RenderError = message;
                            throw new PluginRenderException(message, error);
                        }
                    }
                });
            }

            static Param ToParameter(EffectParameter parameter)
            {
                if (parameter == null || !TextFits(parameter.Name, 28) || !Enum.IsDefined(parameter.Kind))
                    throw new InvalidDataException("Invalid parameter name or kind.");
                double min = parameter.Min, max = parameter.Max;
                var choices = parameter.Choices?.ToArray();
                bool discrete = parameter.Kind != ParameterKind.Number;
                if (parameter.Kind == ParameterKind.Choice)
                {
                    if (choices == null || choices.Length < 2 || choices.Length > 64 || choices.Any(choice => !TextFits(choice, 64)))
                        throw new InvalidDataException("Choice parameters require 2 to 64 nonempty labels.");
                    min = 0; max = choices.Length - 1;
                }
                if (parameter.Kind == ParameterKind.Color) { min = int.MinValue; max = int.MaxValue; }
                if (!double.IsFinite(min) || !double.IsFinite(max) || !double.IsFinite(parameter.Default) ||
                    min < int.MinValue || max > int.MaxValue || min >= max ||
                    parameter.Default < min || parameter.Default > max ||
                    (discrete && (min != Math.Truncate(min) || max != Math.Truncate(max) ||
                                  parameter.Default != Math.Truncate(parameter.Default))))
                    throw new InvalidDataException("Invalid range or default for " + parameter.Name + ".");
                return new Param { Name = parameter.Name, Min = min, Max = max, Def = parameter.Default,
                    Int = discrete, Color = parameter.Kind == ParameterKind.Color, Choices = choices };
            }
        }

        sealed class PackageLoadContext : AssemblyLoadContext
        {
            readonly AssemblyDependencyResolver dependencies;
            readonly string folder;
            public PackageLoadContext(string entry) : base(Path.GetFileNameWithoutExtension(entry), isCollectible: true)
            {
                dependencies = new AssemblyDependencyResolver(entry);
                folder = Path.GetDirectoryName(entry);
            }

            protected override Assembly Load(AssemblyName name)
            {
                var sdk = typeof(IPaintClonePlugin).Assembly;
                if (name.Name == sdk.GetName().Name) return sdk;
                string resolved = dependencies.ResolveAssemblyToPath(name);
                if (resolved != null) return LoadManagedFile(resolved);
                string adjacent = Path.Combine(folder, name.Name + ".dll");
                return File.Exists(adjacent) ? LoadManagedFile(adjacent) : null;
            }

            internal Assembly LoadManagedFile(string path)
            {
                path = CheckedPackageFile(folder, path);
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                return LoadFromStream(file);
            }

            protected override IntPtr LoadUnmanagedDll(string name)
            {
                string path = dependencies.ResolveUnmanagedDllToPath(name);
                return path == null ? IntPtr.Zero : LoadUnmanagedDllFromPath(CheckedPackageFile(folder, path));
            }
        }
    }

    internal sealed class PluginRenderException : Exception
    {
        public PluginRenderException(string message, Exception inner) : base(message, inner) { }
    }
}
