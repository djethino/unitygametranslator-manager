# Third-Party Licenses

This document lists the third-party components used by UnityGameTranslator Manager.

## Bundled in the executable

### .NET Runtime

- **Source:** https://github.com/dotnet/runtime
- **License:** MIT
- **Copyright:** .NET Foundation and Contributors

Shipped inside the executable so the tool runs without asking the user to install anything.

### Microsoft.Win32.Registry

- **Source:** https://github.com/dotnet/runtime
- **License:** MIT
- **Copyright:** .NET Foundation and Contributors

Used on Windows to locate Steam and GOG installations.

### System.Security.Cryptography.Pkcs

- **Source:** https://github.com/dotnet/runtime
- **License:** MIT
- **Copyright:** .NET Foundation and Contributors

Reads the Authenticode signature of Unity's engine modules, so that none is copied into a game
unless Unity signed it.

### Avalonia

- **Source:** https://github.com/AvaloniaUI/Avalonia
- **License:** MIT
- **Copyright:** The AvaloniaUI Project

The interface framework, with its Fluent theme. Shipped inside the executable.

### Inter

- **Source:** https://github.com/rsms/inter
- **License:** SIL Open Font License 1.1
- **Copyright:** Rasmus Andersson — "Inter" is a Reserved Font Name

The font the window renders with, shipped inside the executable through the
`Avalonia.Fonts.Inter` package (MIT). It travels with the tool so the interface reads the same on
every machine, and so it reads at all on a system carrying no suitable font of its own. It covers
Latin, Greek and Cyrillic; anything outside that is drawn by the system's own fonts.

### LibCpp2IL, Iced, AssetRipper.Primitives and WasmDisassembler

Read the native code of a game built with IL2CPP (which text each part of it uses, and how it makes the
names it shows), as data: nothing of the game is loaded or run. All four are MIT, managed code with no
native calls, no network, no process and no file written; each version is pinned exactly and restored
from a lock file.

- **Samboy063.LibCpp2IL** — https://github.com/SamboyCoding/Cpp2IL — **License:** MIT —
  Copyright (c) Samboy063 2019-2023. Names which address of the game's binary is the slot of which
  literal, from its `global-metadata.dat`.
- **Iced** — https://github.com/icedland/iced — **License:** MIT — Copyright (C) 2018-present iced
  project and contributors. Decodes the x86 and x64 instructions of the binary.
- **AssetRipper.Primitives** — https://github.com/AssetRipper/AssetRipper.Primitives — **License:** MIT —
  Copyright (c) 2022-2024 ds5678. Unity versions, used by LibCpp2IL.
- **Samboy063.WasmDisassembler** — https://github.com/SamboyCoding/Cpp2IL — **License:** MIT — used by
  LibCpp2IL (WebAssembly builds, which this tool does not read).

### ZstdSharp

- **ZstdSharp.Port** — https://github.com/oleg-st/ZstdSharp — **License:** MIT — Copyright (c) 2021-present
  Oleg Stepanischev. Opens texts a game stored under Zstandard compression. Managed code with no native
  calls, no network, no process and no file written; pinned exactly and restored from a lock file.

### AssetRipper/Tpk (Unity type trees) and the LZMA SDK

How the Fonts in the game card reads a game's fonts from its data files, through `common`
(`UnityFiles/`).

- **AssetRipper/Tpk** — https://github.com/AssetRipper/Tpk — **License:** MIT. Its dump of Unity's
  class layouts is the source of the generated table `UnityFiles/FontLayouts.Tables.g.cs`. No code
  of theirs is shipped.
- **LZMA SDK** — https://www.7-zip.org/sdk.html — Igor Pavlov, **public domain**. The decoder in
  `UnityFiles/LzmaDecoder.cs` is written after its reference decoder (`LzmaSpec.cpp`).

## Downloaded, never redistributed

The tool downloads these from their official release pages, at the user's request, and verifies
the archive against a published checksum. **No copy of them is hosted or bundled here.**

### BepInEx

- **Source:** https://github.com/BepInEx/BepInEx
- **License:** LGPL-2.1
- **Copyright:** BepInEx contributors

### MelonLoader

- **Source:** https://github.com/LavaGang/MelonLoader
- **License:** Apache-2.0
- **Copyright:** Lava Gang and contributors

### Ollama

- **Source:** https://github.com/ollama/ollama
- **License:** MIT
- **Copyright:** Ollama contributors

Offered as an optional local translation backend. **The models it downloads are not covered by
Ollama's licence** — each carries its own terms (Llama Community Licence, Gemma Terms of Use,
Apache-2.0 for others). The user chooses and downloads them; no model weights are hosted or
mirrored here.

### UnityGameTranslator (the mod)

- **Source:** https://github.com/djethino/unitygametranslator
- **License:** AGPL-3.0

## Copied or downloaded from Unity, at the user's request

### Unity's .NET class libraries (Mono)

- **Source:** a Unity editor installed on the same computer, or Unity's own editor package on
  `download.unity3d.com`, read only as far as the libraries
- **License:** MIT (Unity's fork of Mono: https://github.com/Unity-Technologies/mono)
- **Copyright:** Mono contributors, Unity Technologies
- **Never hosted, mirrored or redistributed by this project.**

Used only for a game that shipped without some of them, and only the files that game lacks.

### Unity engine modules (`UnityEngine.dll`, `UnityEngine.*Module.dll`)

- **Owner:** Unity Technologies — proprietary, covered by Unity's terms of service
- **Never hosted, mirrored or redistributed by this project.**

Needed only by a game whose build stripped its own engine modules. The tool either copies them
from another Unity game or Unity editor already installed on the same computer, or downloads
them from Unity's own servers (`download.unity3d.com`) after saying so and showing Unity's terms.
A module copied from this computer is used only when its Authenticode signature by Unity
Technologies verifies. A module downloaded from Unity's server may carry none, since Unity signs
neither its Linux builds nor versions before 2020; one whose signature is present and fails is
refused whatever its origin.

### AssetsTools.NET (tables only)

How the Manager reads the texts of a Mono game's scripts from its data files
(`src/UnityGameTranslator.Manager.Core/GameFiles/`, see its `VENDORED.md`).

- **Source:** https://github.com/nesrak1/AssetsTools.NET
- **License:** MIT
- **Copyright:** Copyright (c) 2020 nesrak1 (the notice below is the repository's `LICENSE`, reproduced as it is)

The layouts Unity writes for its own built-in types (Gradient, AnimationCurve, GUIStyle and a few
structs), and the Unity versions each variant starts at, are taken from its `CommonMonoTemplateHelper`.
No code of theirs is shipped and the library is not a dependency.

> MIT License
>
> Copyright (c) 2020 nesrak1
>
> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all
> copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

## Notes

Games are never modified beyond adding the loader and plugin files, and — for a game that lacks
them — the libraries and engine modules above, all of which are recorded in an install receipt so
they can be removed exactly. They go in a folder of their own; none of the game's own files is
replaced or altered.
