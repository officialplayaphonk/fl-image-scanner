# FL Image Scanner

Scan FL Studio projects (`.flp`) and ZIP bundles for images in **Harmor** and **BeepMap**. Remove the image data or the instruments, then save a separate copy. The scanner runs locally on 64-bit Windows with .NET Framework 4.8 or later.

[Download v1.4.0](https://github.com/officialplayaphonk/fl-image-scanner/releases/tag/v1.4.0) · [Build from source](#build-from-source) · [Import screen](import.png) · [Activity log](activity-log.png)

## A note from me

I built this with AI. Call it “quote on quote slop coded.” You’re free to look through the code, check what it does, and build it yourself.

**Use it at your own risk.** I’m sharing this project as-is and take no responsibility for lost work, damaged files, or other consequences of using it. Keep a backup. Both cleanup modes can change how your project sounds.

## VirusTotal reports for v1.4.0

| Release file | Detections when checked | Report |
| --- | --- | --- |
| Windows executable (unsigned) | 1 of 69, SecureAge | [EXE report](https://www.virustotal.com/gui/file/a1cb76de13a4751d80d797da19f014f17dd3e14a632f17097a712fadc8522516?nocache=1) |
| Original source ZIP | 0 of 63 | [Source ZIP report](https://www.virustotal.com/gui/file/e41d2ec61c6ac5ad3b09a5b5c8235cee79f8be08b2d320adb03bb2ad893cd135?nocache=1) |

I suspect the single SecureAge detection is a **false positive**, but I don’t have confirmation. Review the reports and source before running anything. The release includes `SHA256SUMS.txt` for both files. The ZIP report covers the attached source package. GitHub’s automatic source archives have different contents.

![FL Image Scanner showing a Harmor image and an embedded BeepMap bitmap with the changes planned for each](results.png)

A green result means the scanner found no targets in the selected mode. A cleaned copy passes a structural rescan, which cannot guarantee that a project is safe to open. [Image-Line recommends updating to FL Studio 2026.2 or later and opening only trusted projects](https://support.image-line.com/action/knowledgebase?ans=1020).

## Use the app

1. Open FL Image Scanner and choose a **Cleanup mode**. **Delete images** keeps the instruments and clears supported image data and references. **Delete plugins** removes every detected Harmor and BeepMap instance, even those without images. This can change playback.
2. Drop one or more `.flp` or `.zip` files onto the window, or choose **Browse files** (`Ctrl+O`). Scanning starts automatically. Use **Add files** to scan more projects. Switching modes rescans all listed files.
3. Select a file at the top to review **Findings** and the changes marked **Planned**. Red indicates detections. A green scan result means zero detections in the selected mode. Loose ZIP images appear separately.
4. Open **Activity log** for details, including why a file **Needs review**. You can also double-click a finding or press `Enter` on it to open the log. **Copy log** copies the selected file’s report.
5. Choose **Save cleaned copy** (`Ctrl+Shift+S`) for each file with supported changes. Pick a new filename. Once the app verifies and saves the copy, the changes read **Applied**. The scan result still describes the original file.

Use `Ctrl+Tab` and `Ctrl+Shift+Tab` to move between files. Press `Esc` to cancel a scan or save. **Clear all** empties the list and leaves files on disk unchanged.

## What the scanner reads

- **Harmor** can store an image as internal synthesis planes in either part of the instrument. The scanner clears the planes and related source field. These planes can also contain material converted from audio. Their original file type is unavailable. The scanner identifies image links by filename or by the header of a matching ZIP asset. Linked audio outside a ZIP is identified by its extension. [Image-Line Harmor manual](https://www.image-line.com/fl-studio-learning/fl-studio-online-manual/html/plugins/Harmor.htm) · [Harmor state layout](https://fileformats.org/audio/music-project/flp/fl1/event-reference/plugins/#harmor-event-213)
- **BeepMap** stores a length-prefixed image. The app identifies the stored format by its header, then substitutes a generated silent bitmap. Version 0 states and version 1 states use different offsets and both are supported. [Image-Line BeepMap manual](https://www.image-line.com/fl-studio-learning/fl-studio-online-manual/html/plugins/BeepMap.htm) · [BeepMap state layout](https://fileformats.org/audio/music-project/flp/plugin/beepmap/)
- **Plugin deletion** removes the entire saved instrument state using the surrounding project or Patcher records. A removed Channel Rack instrument leaves an empty Sampler channel so patterns can retain the channel ID. Instrument sound and plugin-specific automation can change. Supported Patcher graphs drop the target nodes and their cables while retaining the other nodes.
- **ZIP bundles** may contain several projects and presets in subfolders. The scanner checks member paths, sizes and checksums and reports file signatures and extension mismatches. In **Delete plugins** mode, bundled `.fst` files are treated as loose presets. The exported bundle retains audio and loose assets, including loose images. Encrypted archives are unsupported. FLP and FST members have a 128 MiB limit, with up to 10,000 entries and 4 GiB of expanded data per bundle.

## FL Studio version coverage

The scanner reads the event-based FLP container used by classic FruityLoops and FL Studio. It handles legacy single-byte names, newer UTF-16 names, and extended FL Studio events. **Delete plugins** uses the containing record with the plugin identity. This lets it discard the state of an identified target even when the image state version is unfamiliar. **Delete images** needs a supported instrument state layout. [Legacy FLP layout](https://fileformats.org/audio/music-project/flp/fl1/) · [FL Studio extended events](https://fileformats.org/audio/music-project/flp/fl26/events/)

| Record | Supported layouts |
| --- | --- |
| Native Harmor image state | Verified state versions `0xB`, `0xC`, `0x10`–`0x13` and supported packed versions |
| Native BeepMap image state | Versions 0 and 1 |
| Native Patcher graph | Versions 3 and 4, including supported nested graphs |
| Fruity Wrapper identity | Versions 1–12 with supported identity metadata. A recognized wrapped Harmor or BeepMap can be removed from supported containers. Its opaque embedded state requires **Delete plugins**. |

Offline checks covered 99 factory projects across 34 save builds, a FL Studio 21.2.3 FLP and ZIP pair, and framing in actual FL Studio 25.2.4 and 26.1.7 fixtures. Legacy checks included factory BeepMap presets marked 2.5.4 and 3.5.0, plus a project fixture based on the 3.5.0 channel preset. These checks establish coverage of the tested layouts. Release-wide playback compatibility remains unverified. [Modern project fixtures](https://github.com/dawhubapp/flpdiff/tree/a9f3a7f134b6eee22a9e37d78925fd1c0b024f14/tests/corpus/re_base)

If the scanner detects an unsupported or ambiguous record that prevents a reliable edit, it marks the file **Needs review** and blocks export. Unrelated plugin states may be skipped. Compatibility depends on the records inside each file. Image-Line's affected range is FruityLoops 2.7 through FL Studio 2026.1. The vendor fix starts at FL Studio 2026.2. [Image-Line security advisory](https://support.image-line.com/action/knowledgebase?ans=1020)

## Other native image loaders

- ZGameEditor Visualizer imports images as layer assets. [Image-Line manual](https://www.image-line.com/fl-studio-learning/fl-studio-online-manual/html/plugins/ZGameEditor%20Visualizer.htm)
- Fruity Dance loads sprite sheets. [Image-Line manual](https://www.image-line.com/fl-studio-learning/fl-studio-online-manual/html/plugins/Fruity%20Dance.htm)
- Legacy Dashboard reads image artwork for custom controls. [Image-Line component API](https://www.image-line.com/fl-studio-learning/fl-studio-online-manual/html/plugins/Dashboard_api.htm)
- Legacy FL FlowStone / SynthMaker can retain imported image assets in a schematic. [Image-Line component reference](https://www.image-line.com/fl-studio-learning/fl-studio-online-manual/downloads/FLowstone_ComponentReference.pdf#page=51)

The scan log reports the presence of these plugins. Their picture data, nested ZIP contents and external files fall outside the two cleanup modes. Image-Line names Harmor and BeepMap in its shared bitmap parser advisory and leaves the wider component list unspecified. [Image-Line security advisory](https://support.image-line.com/action/knowledgebase?ans=1020)

## Build from source

Open PowerShell in the folder containing `Build.ps1` and run the script below. It uses the compiler supplied by the 64-bit .NET Framework installation and writes `FL Image Scanner.exe` next to the source files. Run the resulting executable to launch the app.

```powershell
.\Build.ps1
```
