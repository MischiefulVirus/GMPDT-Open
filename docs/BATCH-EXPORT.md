# Batch export and cover variants

Open **File → Batch Export and Cover Variants**. Everything runs on your computer.

## Export a folder

1. Pick **Image folder**, then choose a source folder and a destination folder.
2. Choose a square output size (16–4096 px) and **PNG**, **WebP**, or both.
3. **Fit with transparency** centers the whole image on a transparent square. **Fill and center crop** covers the square and may crop the edges.
4. Optionally choose a **saved effect recipe** (.gmpfx), such as VHS Cover saved from the effect stack editor. The same steps run on each resized image.
5. Click **Preview plan** to see the names and a sample. Nothing is written yet.
6. Click **Export planned files**. Finished files are kept if you cancel. A failed input is reported without stopping the rest.

Only files in the selected source directory are considered. The batch exports still 8-bit images, not frame animations or precision projects. For a precision PNG, make an explicit 8-bit copy from the editor first.

## Generate cover variants from CSV

1. Make a cover as an OpenRaster (.ora) project. In an **editable text layer**, type placeholders such as {{title}} or {{artist}}. Keep the type style and position you want in the output; text is not automatically shrunk.
2. Save a UTF-8 CSV. Column names match placeholders without braces. Headers are case-insensitive; use letters, digits, and underscores, starting with a letter. The optional filename column controls the output stem.
3. Pick **Cover template + CSV** in the batch window. Select the project, CSV, and output folder, then preview and export.

Example CSV:

    title,artist,filename
    Sunset,Catalina,01-sunset
    "Rain, Again",Catalina,02-rain-again

Each row produces a flattened PNG/WebP from the same project. An optional saved effect recipe runs on the finished square. The template remains editable and unchanged. Draft layers are excluded as in the normal export. Use the same installed fonts as the template designer if you need a matching appearance; check the sample for fallback fonts.

The planner adds numeric suffixes when names collide. If another file appears at a planned name after preview, GMPDT reports that output as failed instead of replacing it. Filenames from CSV stay in the selected destination folder. A batch is limited to 500 source files or 500 CSV rows.
