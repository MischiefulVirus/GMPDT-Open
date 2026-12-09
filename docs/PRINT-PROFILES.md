# Print profiles and CMYK PSD

GMPDT's editing canvas remains sRGB. **Studio → Document Print Profile** stores a
CMYK destination ICC profile with the OpenRaster project. Assigning or clearing
the profile is undoable and never changes the editing pixels. Only the profile's
display filename is retained, not its original location. GMPDT embeds the ICC
payload in a private OpenRaster extension so the project can move to another
machine. Choose **.ora** when saving a document with an assigned profile.

**Studio → CMYK Soft Proof** reuses that destination profile, if assigned. It is
a snapshot on white, not a persistent color-management transform of the viewport
or a monitor-calibrated preview.

**Studio → Export CMYK PSD** creates a new, flattened 8-bit print derivative
using Little CMS: sRGB to the assigned printer profile (relative colorimetric
with black-point compensation). If none is assigned, the exporter asks for a
one-time profile without assigning it to the document. It composites
transparency onto white, excludes draft layers, writes four CMYK channels with
the profile embedded, and does not change or replace the source document as
part of the export workflow. The working layers remain in the source project.
This is not editable layered CMYK PSD, CMYK document editing, or 16-bit CMYK
interchange. Standard RGB PSD remains the choice for its supported layer subset.

ICC conversion requires Little CMS 2, available as `liblcms2.so.2` on Linux or
`lcms2.dll` on Windows; GMPDT does not bundle the native library or any printer
profiles. Use a CMYK **output** profile from your print provider and check its
terms before redistributing it with a project or derivative. Generic
**Export CMYK TIFF** remains a separate unprofiled operation.
