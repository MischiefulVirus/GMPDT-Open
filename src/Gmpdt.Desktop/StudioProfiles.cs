// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PaintClone
{
    /// <summary>
    /// An explicitly saved snapshot of the Studio side panels. Widths are the widths to
    /// restore when a panel is shown again; a hidden panel still keeps its width.
    /// </summary>
    public sealed class StudioProfile
    {
        public StudioProfile(string name, bool toolsVisible, bool inspectorVisible,
            double toolsWidth, double inspectorWidth, bool dockSwapped = false,
            string inspectorOrder = null, int floatingPanels = 0)
        {
            Name = name;
            ToolsVisible = toolsVisible;
            InspectorVisible = inspectorVisible;
            ToolsWidth = toolsWidth;
            InspectorWidth = inspectorWidth;
            DockSwapped = dockSwapped;
            InspectorOrder = NormalizeInspectorOrder(inspectorOrder);
            FloatingPanels = floatingPanels is >= 0 and <= 7 ? floatingPanels : 0;
        }

        public string Name { get; }
        public bool ToolsVisible { get; }
        public bool InspectorVisible { get; }
        public double ToolsWidth { get; }
        public double InspectorWidth { get; }
        public bool DockSwapped { get; }
        public string InspectorOrder { get; }
        public int FloatingPanels { get; }
        public bool IllustrationShortcuts { get; init; }
        internal const int AllInspectorPanels = 7;
        private int hiddenPanels;
        // Zero preserves the original layout for profiles written before per-panel visibility.
        public int HiddenPanels
        {
            get => hiddenPanels;
            init => hiddenPanels = value is >= 0 and <= AllInspectorPanels ? value : 0;
        }

        internal static string NormalizeInspectorOrder(string order)
        {
            // H=History, L=Layers, C=Colors. Only complete permutations are valid.
            if (order is "HLC" or "HCL" or "LHC" or "LCH" or "CHL" or "CLH") return order;
            return "HLC";
        }
    }

    // These are session-only templates, not user profiles. They never consume a saved
    // layout slot or shadow a user entry, even if someone saves under the same name.
    internal static class StudioLayoutStarters
    {
        internal static readonly IReadOnlyList<(StudioProfile Layout, string Tip)> Choices =
            Array.AsReadOnly(new (StudioProfile, string)[]
            {
                (new StudioProfile("FireAlpaca-inspired drawing", true, true, 144, 320,
                    inspectorOrder: "LCH") { IllustrationShortcuts = true },
                    "Wider tools, Layers above Colors, and shortcuts for rulers, reference images and comics."),
                (new StudioProfile("Photoshop-inspired editing", true, true, 64, 300,
                    inspectorOrder: "CHL"),
                    "A narrow tool rail and a right-hand stack with Colors at the top and Layers below History.")
            });
    }

    /// <summary>
    /// Reads and writes named Studio layout snapshots in an app-local JSON file. Reads are
    /// bounded, missing or corrupt data falls back to an empty set, and writes replace the
    /// file atomically so an interrupted save cannot leave a partial profile behind.
    /// </summary>
    public sealed class StudioProfileStore
    {
        public const int MaxNameLength = 64;
        public const int MaxProfiles = 100;

        // A whole file of profiles is small; refusing anything larger keeps reads bounded
        // even if the file was replaced by something unexpected.
        private const int MaxFileBytes = 128 * 1024;
        private const int FormatVersion = 1;

        public const double DefaultToolsWidth = 100;
        public const double MinToolsWidth = 55;
        public const double MaxToolsWidth = 225;
        public const double DefaultInspectorWidth = 276;
        public const double MinInspectorWidth = 260;
        public const double MaxInspectorWidth = 520;

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            MaxDepth = 8,
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly string filePath;

        public StudioProfileStore(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("A file path is required.", nameof(filePath));
            this.filePath = Path.GetFullPath(filePath);
        }

        public string FilePath => filePath;

        /// <summary>
        /// Resolves the app-local config directory: XDG_CONFIG_HOME when set, otherwise the
        /// OS LocalApplicationData folder, always under a GMPDT subfolder.
        /// </summary>
        public static string ResolveDirectory()
        {
            string root = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrWhiteSpace(root))
                root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root)) return null;
            return Path.Combine(root, "GMPDT");
        }

        public static StudioProfileStore CreateDefault()
        {
            string directory = ResolveDirectory();
            return directory == null ? null : new StudioProfileStore(Path.Combine(directory, "studio-profiles.json"));
        }

        /// <summary>Loads all valid profiles, returning an empty list if the file is absent or unusable.</summary>
        public IReadOnlyList<StudioProfile> Load()
        {
            try
            {
                if (!File.Exists(filePath)) return Array.Empty<StudioProfile>();
                byte[] bytes = ReadBounded(filePath);
                if (bytes.Length == 0) return Array.Empty<StudioProfile>();

                var file = JsonSerializer.Deserialize<ProfileFileDto>(bytes, SerializerOptions);
                if (file?.Profiles == null) return Array.Empty<StudioProfile>();

                var profiles = new List<StudioProfile>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var dto in file.Profiles)
                {
                    if (dto == null) continue;
                    string name = NormalizeName(dto.Name);
                    if (name == null || !seen.Add(name)) continue;
                    profiles.Add(new StudioProfile(name, dto.ToolsVisible, dto.InspectorVisible,
                        ClampTools(dto.ToolsWidth), ClampInspector(dto.InspectorWidth),
                        dto.DockSwapped, dto.InspectorOrder, dto.FloatingPanels)
                        { IllustrationShortcuts = dto.IllustrationShortcuts, HiddenPanels = dto.HiddenPanels });
                    if (profiles.Count >= MaxProfiles) break;
                }
                return profiles;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or InvalidDataException or JsonException or NotSupportedException or InvalidOperationException
                or ArgumentException or FormatException)
            {
                return Array.Empty<StudioProfile>();
            }
        }

        public StudioProfile Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string trimmed = name.Trim();
            foreach (var profile in Load())
                if (string.Equals(profile.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                    return profile;
            return null;
        }

        /// <summary>Adds or replaces a profile by name and writes the set atomically.</summary>
        public bool Save(StudioProfile profile) => Save(profile, replace: true);

        internal bool Save(StudioProfile profile, bool replace)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            string name = NormalizeName(profile.Name) ??
                throw new ArgumentException(
                    $"Give the layout a name of at most {MaxNameLength} characters.", nameof(profile));

            using var update = LockUpdate();
            var profiles = new List<StudioProfile>();
            foreach (var existing in Load())
            {
                if (string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (!replace) return false;
                }
                else
                    profiles.Add(existing);
            }
            profiles.Add(new StudioProfile(name, profile.ToolsVisible, profile.InspectorVisible,
                ClampTools(profile.ToolsWidth), ClampInspector(profile.InspectorWidth),
                profile.DockSwapped, profile.InspectorOrder, profile.FloatingPanels)
                { IllustrationShortcuts = profile.IllustrationShortcuts, HiddenPanels = profile.HiddenPanels });
            if (profiles.Count > MaxProfiles)
                profiles.RemoveRange(0, profiles.Count - MaxProfiles);

            Write(profiles);
            return true;
        }

        internal bool Rename(string name, string replacement)
        {
            replacement = NormalizeName(replacement) ?? throw new ArgumentException(
                $"Give the layout a name of at most {MaxNameLength} characters.", nameof(replacement));
            using var update = LockUpdate();
            var profiles = new List<StudioProfile>(Load());
            int index = profiles.FindIndex(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            int existing = profiles.FindIndex(profile => string.Equals(profile.Name, replacement, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0 && existing != index)
                throw new ArgumentException("A layout with that name already exists.", nameof(replacement));

            var profile = profiles[index];
            profiles[index] = new StudioProfile(replacement, profile.ToolsVisible, profile.InspectorVisible,
                profile.ToolsWidth, profile.InspectorWidth, profile.DockSwapped, profile.InspectorOrder, profile.FloatingPanels);
            Write(profiles);
            return true;
        }

        internal bool Delete(string name)
        {
            using var update = LockUpdate();
            var profiles = new List<StudioProfile>(Load());
            if (profiles.RemoveAll(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)) == 0)
                return false;
            Write(profiles);
            return true;
        }

        private FileStream LockUpdate()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath));
            return new FileStream(filePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        private static byte[] ReadBounded(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var buffer = new byte[MaxFileBytes + 1];
            int total = 0, read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
                total += read;
            if (total > MaxFileBytes) throw new InvalidDataException("Layout profile file is too large.");
            Array.Resize(ref buffer, total);
            return buffer;
        }

        private void Write(List<StudioProfile> profiles)
        {
            var file = new ProfileFileDto { Version = FormatVersion, Profiles = new List<ProfileDto>(profiles.Count) };
            foreach (var profile in profiles)
                file.Profiles.Add(new ProfileDto
                {
                    Name = profile.Name,
                    ToolsVisible = profile.ToolsVisible,
                    InspectorVisible = profile.InspectorVisible,
                    ToolsWidth = profile.ToolsWidth,
                    InspectorWidth = profile.InspectorWidth,
                    DockSwapped = profile.DockSwapped,
                    InspectorOrder = profile.InspectorOrder,
                    FloatingPanels = profile.FloatingPanels,
                    IllustrationShortcuts = profile.IllustrationShortcuts,
                    HiddenPanels = profile.HiddenPanels,
                });

            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(file, SerializerOptions);
            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string temp = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, filePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string trimmed = name.Trim();
            return trimmed.Length == 0 || trimmed.Length > MaxNameLength ? null : trimmed;
        }

        private static double ClampTools(double width) =>
            double.IsFinite(width) ? Math.Clamp(width, MinToolsWidth, MaxToolsWidth) : DefaultToolsWidth;

        private static double ClampInspector(double width) =>
            double.IsFinite(width) ? Math.Clamp(width, MinInspectorWidth, MaxInspectorWidth) : DefaultInspectorWidth;

        private sealed class ProfileFileDto
        {
            public ProfileFileDto()
            {
            }

            public int Version { get; set; }
            public List<ProfileDto> Profiles { get; set; }
        }

        private sealed class ProfileDto
        {
            public ProfileDto()
            {
            }

            public string Name { get; set; }
            public bool ToolsVisible { get; set; }
            public bool InspectorVisible { get; set; }
            public double ToolsWidth { get; set; }
            public double InspectorWidth { get; set; }
            public bool DockSwapped { get; set; }
            public string InspectorOrder { get; set; }
            public int FloatingPanels { get; set; }
            public bool IllustrationShortcuts { get; set; }
            public int HiddenPanels { get; set; }
        }
    }
}
