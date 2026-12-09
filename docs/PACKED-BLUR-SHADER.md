# Verify or rebuild the packed blur shader

The unified editor embeds one application-owned compute shader.
[`PackedBlur.comp`](../src/Gmpdt.Core/GpuShaders/PackedBlur.comp) is the source;
[`PackedBlurSpirv.g.cs`](../src/Gmpdt.Core/PackedBlurSpirv.g.cs) embeds its
compiled Vulkan 1.0 SPIR-V. Ordinary editor builds and installed copies do not
need a GLSL compiler, validator, or loose `.spv` file.

## Verify an existing checkout

Run from the repository root:

```text
python scripts/packed-blur-shader.py --check
```

This uses only Python 3.10+ standard libraries. It compares SHA-256 hashes of
the LF-normalized source and exact decoded bytes against the
[lock file](../scripts/packed-blur-shader.lock.json). It also checks canonical
C# formatting and the SPIR-V 1.0 header. It does not compile or run the shader.

If SPIRV-Tools is installed, add `--validate` to run
`spirv-val --target-env vulkan1.0` on the embedded bytes. Validator success is
not proof that those bytes came from this source. To check that too, use the
glslang toolchain recorded in the lock:

```text
python scripts/packed-blur-shader.py --rebuild-check --validate
```

The verifier requires the recorded full `glslangValidator --version` output
for byte comparison and then checks the actual rebuilt bytes. A banner
match alone does not prove two toolchain builds are identical. Different
compiler releases or package builds can emit different bytes. For release
automation that recompiles, pin the compiler/package or toolchain image by
digest, rather than assuming the hosted runner's default package matches.

## Stage an intentional change

1. Edit the GLSL source. With `glslangValidator` and `spirv-val` on PATH, run:

   ```text
   python scripts/packed-blur-shader.py --stage packed-blur-review
   ```

   The script uses `glslangValidator -V --target-env vulkan1.0 -Os`, validates
   the resulting module, then writes the new C# embedding and lock into the
   requested new directory. The current embedding and lock remain untouched.
   Use absolute executable paths with `--compiler` or `--validator` if needed.

2. Review the source, compiler banner, and both new hashes. Copy the staged
   `PackedBlurSpirv.g.cs` to `src/Gmpdt.Core/` and
   `packed-blur-shader.lock.json` to `scripts/`. Review the three changes
   together and rerun `--rebuild-check --validate`. Do not add a loose
   `.spv` binary or the staging directory.
3. Run the kernel, fallback, and editor tests below. Record the source
   commit, toolchain, test route, and render comparison.

## Proposed CI coverage

- **Static guard (Windows and Linux):** after the existing Python setup in the
  unified workflow, run `python scripts/packed-blur-shader.py --check`. A
  separate toolchain-pinned job may use `--rebuild-check --validate`; a validator
  alone can run `--check --validate` when SPIRV-Tools is available.
- **CPU route and headless behavior (Windows and Linux):** with
  `GMPDT_GPU_EFFECTS=off`, run a focused portable-profile suite containing
  `PackedArgbBoxBlurTests`, `EffectComputeContextTests`, `EffectDiscoveryTests`,
  `EffectComparisonTests`, `EffectPreviewTests`, and `EffectRepeatParityTests`.
  Set the variable for that test process only. Also exercise an eligible effect
  with a deliberately unavailable Vulkan backend, if a deterministic test
  seam is present. Assert the CPU reference pixels and CPU diagnostic rather
  than relying on a headless runner to lack a driver. Upload the TRX with its
  platform and source commit.
- **Vulkan kernel dispatch (separate, optional validation lane):** run
  `VulkanBlurBackendTests`. On a Linux runner configured explicitly with a Mesa
  software ICD, set `GMPDT_EXPECT_VULKAN=SoftwareVulkan` so missing Vulkan is a
  failure rather than an optional skip. Select the runner's actual Lavapipe ICD
  file, not a path copied from another distribution. This tests software Vulkan
  kernel output and rejection by the production hardware-only route, not GPU
  acceleration. For hardware evidence use a known physical adapter and require
  `GMPDT_EXPECT_VULKAN=Hardware`. Keep those results separate from headless
  menu coverage and any timing comparisons.

See [effect workflow verification](EFFECT-WORKFLOW-VERIFICATION.md) for the
separate desktop smoke and exact-build reporting checklist.
