# Interface rendering preferences

GMPDT normally uses Avalonia's automatic rendering mode. On Windows it tries
ANGLE first, then software; on X11/XWayland it tries GLX first, then software.

Set `GMPDT_UI_RENDERER` before launch to change this for that process:

- `auto`: use the usual modes above.
- `gpu`: also try WGL on Windows or EGL on X11 before falling back to software.
  This is a preference, not a requirement or confirmation of a hardware GPU.
- `software`: use the interface software rasterizer on Windows or X11/XWayland.
  Avalonia's native Wayland backend doesn't have this option; GMPDT selects
  X11/XWayland instead. That requires a working display and `DISPLAY` value.
  Native Wayland with `auto` or `gpu` retains Avalonia's own EGL settings.

Linux:

```sh
GMPDT_UI_RENDERER=gpu ./GMPDT
GMPDT_UI_RENDERER=software ./GMPDT
```

Windows PowerShell:

```powershell
$env:GMPDT_UI_RENDERER = 'gpu'
.\GMPDT.exe
Remove-Item Env:GMPDT_UI_RENDERER
```

Open **Settings → Graphics → Graphics Diagnostics…** to compare the startup preference, the
configured fallback order, and the actual Skia context observed in the dialog.
A graphics API may run through a software driver. The dialog does not identify
or benchmark a physical GPU. The display compositor and the editor's
image-processing compute are separate: switching this setting never enables or
disables image-processing GPU compute or changes saved samples.


## Effect compute

Vulkan effect compute is optional and separate from the interface. On Windows
and Linux, GMPDT can route larger **Surface Blur** and **Motion Blur** jobs from
the background effect worker to a real Vulkan device. It does not select a
software Vulkan device as a GPU. The UI is not blocked waiting for a compute
job, and a driver or allocation failure falls back to the CPU. Live adjustment
layers and other synchronous compositing retain the CPU path.

- Small effect jobs and Box Blur stay on the CPU. The rolling CPU Box Blur
  is typically faster than a transfer to and from the GPU.
- GPU startup has a one-time cost; gains depend on image size, radius,
  workload, and driver. Effects preserve the existing packed ARGB results.
- Set `GMPDT_GPU_EFFECTS=off` before launch to disable effect compute without
  changing interface rendering. Check **Settings → Graphics → Graphics Diagnostics…** to see
  the backend that last handled an eligible effect.
- Denpa image resampling uses SIMD on supported CPUs while preserving the
  original rounding and fallback. In the end-to-end comparison, moving common
  large resizes to Vulkan did not reliably beat this faster CPU path.
- Preview staging no longer makes an extra full-size copy for display. This
  is a separate CPU/memory improvement, not a claim of GPU compositing.

Use **Test effect GPU** in **Graphics Diagnostics** to run a tiny known-image
Vulkan job and compare the returned pixels against the expected result. A
passing run reports the device it actually used. A missing or failed device
continues to use CPU effects; the test is optional, never changes an open
document, and is not a speed benchmark.

The Skia graphics-context label describes interface rendering, not effect
compute. Software Vulkan is not evidence of physical hardware acceleration.
On Linux, the diagnostics note also distinguishes X11/XWayland, where pen
pressure is available when the driver delivers pen events, from native
Wayland, where tablet pressure has not been verified.

### Verification scope

On a Linux test machine, a private display verified real Avalonia Skia OpenGL
frames on Intel UHD Graphics and GeForce RTX 2060 under native Wayland and
XWayland. The forced-software test rendered through Skia software. This
does not measure UI frame speed or demonstrate physical Windows rendering.

Integrated compute tests separately verified both physical devices, software
Vulkan for parity testing, and the production fallback when Vulkan is missing.
The production backend does not choose software Vulkan for acceleration. The
pixel oracle checks clamped edges, alpha and hidden RGB, cancellation and
unchanged source pixels.

One warm RTX 2060 benchmark at 512 × 512 measured Surface Blur (radius 8) at
about 73 ms on the reference CPU path versus 4 ms on Vulkan. Results vary by
driver, scene, and setup overhead; small previews and unrelated filters are not
covered by that measurement. The Windows diagnostic was also run with an
RTX 2060: its three test pixels matched on physical Vulkan compute.
That does not verify the Windows interface renderer on that GPU. Portable
Windows tests verify package behavior independently of a particular card.
