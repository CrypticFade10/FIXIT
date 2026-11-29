# FIXIT Desktop

FIXIT is a Windows desktop utility for identifying files by their contents and fixing missing or incorrect extensions. It scans the selected folder and its subfolders.

## Run

Extract the ZIP, then open FIXIT.exe on Windows. Choose a folder and click **Scan folder** to preview the changes. Clear the checkbox for any file you want to leave alone, then click **Apply selected** and confirm.

FIXIT skips collisions, links and junctions within the selected folder, and unidentified formats. If a file changes after the scan or its destination becomes occupied, FIXIT skips it during apply. Each apply run writes a FIXIT-Renames-*.log file in the selected folder.

Detection recognises signatures and container metadata. It covers common image, audio, video, archive, document and font formats, including WAV, AVI, WebP, Matroska, WebM, EPUB and common Office Open XML variants. Legacy OLE files such as .doc, .xls and .ppt share a container signature and are left alone.

## Build from source

From a source checkout, run Build.ps1 in PowerShell on a 64-bit Windows machine with .NET Framework 4.8. The script compiles App.cs and Scanner.cs and writes FIXIT.exe beside them. The application uses Windows Forms and the .NET Framework bundled with Windows 11. No Python installation is required.

## Publish a new version

Update Version.txt and ReleaseNotes.md together on main. GitHub Actions builds the Windows ZIP and publishes a release for that version. The Publish FIXIT Desktop workflow can also be run manually from main.
