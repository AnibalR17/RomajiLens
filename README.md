# Romaji Lens

A Windows desktop overlay for reading Japanese text from the screen. Each hiragana character has its romaji directly underneath. The fluent reading and the original Japanese appear below. Screenshots stay in memory. Both OCR and pronunciation lookup run locally.

For **きょう**, the individual columns show **k · yo · u** and the word reads **kyō**. For **がっこう**, they show **ga · k · ko · u** and the word reads **gakkō**. Small kana combine with neighboring sounds. Particles can also change pronunciation, as in **は** pronounced **wa**.

## Install and update

Run **RomajiLens-win-Setup.exe** from the [latest GitHub release](https://github.com/AnibalR17/RomajiLens/releases/latest). If you use the original v1.0.0 ZIP, close that copy and run the installer once. Launch the installed app from Start afterward. A portable build is also available. Extract the whole portable ZIP and run **Romaji Lens.exe** from the top-level folder.

The app checks for stable releases at startup and downloads updates in the background. Select **Restart to update** to apply a downloaded version immediately, or reopen the app later to apply it automatically. **Check for updates** also works while the app is open. The package includes the .NET desktop runtime and Japanese OCR models. Native OCR requires the [x64 Visual C++ v14 runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe).

Screen captures stay on your computer. Clicking a lookup sends the chosen character or passage to Google, or the chosen character to Wiktionary for origin lookups.

## Use the overlay

1. Launch Romaji Lens. Make the Japanese text visible in the app you want to read.
2. Press **Ctrl + Alt + S**, or click **Select region**. Drag a box around one line or a short paragraph. Release to see the first reading. **Esc** cancels a selection.
3. When the text changes, press **Ctrl + Alt + R** to read the same coordinates. Reselect if you move the source window.

Click an **underlined gold kanji** in the original Japanese line to search Google for that character’s English meaning. Click the **hiragana**, **romaji**, other Japanese text, or **Translate ↗** to open the entire recognized passage in Google Translate with English selected. The button works even when the entire passage is kanji.

Right-click an **underlined gold kanji** to open its English Wiktionary entry at **Glyph origin**. When that section is missing, check the entry’s Japanese and etymology sections for historical notes.

The reading stays on top. Click **×** to dismiss it. The app stays available from the taskbar, where **Read again** also works if another app has taken the shortcut. Close the main window to quit.

## Open in VS Code

Open **RomajiLens.code-workspace** with the C# extension installed and press **F5**. Building from source requires Windows x64, the .NET 10 SDK, and NuGet access on the first restore.

```powershell
dotnet run --project RomajiLens.csproj
```

## Publish a release

To publish a new stable version, update the three-part `Version` in **RomajiLens.csproj**, commit the change, and build on Windows x64 with the .NET 10 SDK. The following commands package the version declared in the project.

```powershell
$version = ([xml](Get-Content -Raw RomajiLens.csproj)).Project.PropertyGroup.Version
$output = "bin/distribution/v$version"
dotnet publish RomajiLens.csproj -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -o "$output/app"
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }
# Install the matching CLI once with: dotnet tool install vpk --version 1.2.161 --tool-path obj/vpk
obj/vpk/vpk.exe pack --packId RomajiLens --packTitle "Romaji Lens" --packAuthors AnibalR17 --packVersion $version --packDir "$output/app" --mainExe RomajiLens.exe --runtime win-x64 --outputDir "$output/releases"
```

Create a draft GitHub release tagged `vMAJOR.MINOR.PATCH` at the same commit. Attach the generated setup executable, portable ZIP, full .nupkg and releases.win.json together, then publish it as the latest stable release.

## Reading quality

Select a whole line with a small margin around the characters. For angled captions, leave enough room for both ends. The reader estimates the line angle, straightens the original pixels and checks the reading direction. A line of text rotated sideways is supported. Japanese typeset vertically with upright characters is a different layout and can still give poor readings.

For low-resolution pictures, select the line tightly. The reader enhances contrast, enlarges small glyphs and compares alternate readings. When strokes have merged, a larger copy of the original picture gives the reader more information. Inspect uncertain kanji against the original text in the overlay.
Small-line recognition runs locally with ONNX Runtime and [PaddleOCR PP-OCRv5 mobile](https://huggingface.co/nakamura196/ppocrv5-mobile-web-onnx). The recognition model is stored as japanese.onnx and its dictionary was converted from JSON to one entry per line. The Apache 2.0 license is included in tessdata.

For a first try, display **今日は晴れです** in large type and select it. The expected reading is **kyō wa hare desu**. A tight crop that includes the whole line usually gives better readings than a full panel with artwork. Vertical text, furigana above a line, and stylized fonts can confuse this version. Unusual names may receive a different reading or retain an unknown character. The original OCR text appears underneath so you can spot recognition errors.

The project uses [Tesseract for .NET](https://github.com/charlesw/tesseract), the [Japanese tessdata_fast 4.1.0 model](https://github.com/tesseract-ocr/tessdata_fast/tree/4.1.0), and [Lucene.NET Kuromoji](https://github.com/apache/lucenenet/tree/Lucene.Net_4_8_0_beta00017/src/Lucene.Net.Analysis.Kuromoji).
