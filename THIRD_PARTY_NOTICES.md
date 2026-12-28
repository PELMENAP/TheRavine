# Third-Party Notices

This document lists third-party code, packages, fonts, and assets currently retained in TheRavine.
All notices below were read from repository files, font `name` tables, NuGet `.nuspec` metadata, or `Library/PackageCache/`.

## Credits Summary

| Component | Source / Version | Copyright / Author | License | Role in Project |
|---|---|---|---|---|
| UniTask | `Assets/Plugins/UniTask/` (`com.cysharp.unitask` 2.5.10, trimmed) | Cysharp, Inc. | MIT (per `package.json`) | Async/await runtime integration (`Linq`, `External`, and unused `Triggers` removed) |
| MTree | `com.warwlock.mtree` 1.2.0 (`625bdc413eb13fb576ed25783bbcc8852f2eb36a`) | Copyright (c) 2025 Warwlock | MIT | Tree baking (`TreeMeshBaker.cs`) and wind integration (`WindField.cs`, `WindZone.prefab`) |
| FastNoiseLite | `Assets/Scripts/ObjectSystem/Map/Tools/FastNoiseLite.cs` (v1.0.1) | Copyright (c) 2020 Jordan Peck & Contributors | MIT | Procedural noise generation |
| R3 | `Assets/Packages/R3.1.3.1` (1.3.1) | © Cysharp, Inc. | MIT | Existing reactive properties and events (31 files) |
| MemoryPack | `Assets/Packages/MemoryPack.1.22.0`, `MemoryPack.Core.1.22.0`, `MemoryPack.Generator.1.22.0` (1.22.0) | © Cysharp, Inc. | MIT | Binary save serialization (10 runtime files, 3 compatibility test files) |
| Microsoft.Bcl.AsyncInterfaces | `Assets/Packages/Microsoft.Bcl.AsyncInterfaces.6.0.0` (6.0.0) | © Microsoft Corporation / .NET Foundation and Contributors | MIT | Transitive dependency of `R3` (via `Microsoft.Bcl.TimeProvider`) |
| Microsoft.Bcl.TimeProvider | `Assets/Packages/Microsoft.Bcl.TimeProvider.8.0.0` (8.0.0) | © Microsoft Corporation / .NET Foundation and Contributors | MIT | Transitive dependency of `R3` |
| System.Collections.Immutable | `Assets/Packages/System.Collections.Immutable.6.0.0` (6.0.0) | © Microsoft Corporation / .NET Foundation and Contributors | MIT | Transitive dependency of `MemoryPack.Core` |
| System.ComponentModel.Annotations | `Assets/Packages/System.ComponentModel.Annotations.5.0.0` (5.0.0) | © Microsoft Corporation / .NET Foundation and Contributors | MIT | Transitive dependency of `R3` |
| System.Runtime.CompilerServices.Unsafe | `Assets/Packages/System.Runtime.CompilerServices.Unsafe.6.1.2` (6.1.2) | © Microsoft Corporation | MIT | Transitive dependency of `R3` and `MemoryPack.Core` |
| System.Threading.Channels | `Assets/Packages/System.Threading.Channels.8.0.0` (8.0.0) | © Microsoft Corporation / .NET Foundation and Contributors | MIT | Transitive dependency of `R3` |
| Inter | `Assets/Resources/UI/Fonts/Inter.ttf` | Copyright 2016 The Inter Project Authors (`https://github.com/rsms/inter`) | SIL OFL 1.1 | UI font |
| Source Code Pro | `Assets/Resources/UI/Fonts/SourceCodePro-Regular.ttf` | © 2023 Adobe (`http://www.adobe.com/`), Reserved Font Name `Source` | SIL OFL 1.1 | Monospace UI / terminal font |
| VT323 | `Assets/Packages/TextMesh Pro/Pixel Times/VT323-Regular.ttf` | Copyright 2011, The VT323 Project Authors (`peter.hull@oikoi.com`) | SIL OFL 1.1 | Bitmap-style display font |
| WebPlus IBM MDA | `Assets/Packages/TextMesh Pro/Pixel Times/web_ibm_mda.ttf` | Outline (vector) version by VileR, 2020 (`http://int10h.org`) | CC BY-SA 4.0 | Bitmap-style display font |
| PDollar Point-Cloud Gesture Recognizer | `Assets/Scripts/Terminal/PDollar/` | Asset Store `packageName: PDollar Point-Cloud Gesture Recognizer` (author/license not bundled in repo) | Unverified — verify original package/source terms | Terminal gesture recognition adaptation |
| Mimic prototype | `Assets/Scripts/EntitySystem/Entities/Mimic/` | Asset Store `packageName: Mimic prototype` (author/license not bundled in repo) | Unverified — verify original package terms | Mimic creature prototype asset/script |
| NuGetForUnity | `Assets/Plugins/NuGet/Editor/` | Editor-only DLLs (license file not bundled in repo) | Unverified — verify upstream NuGetForUnity license | Editor package manager for retained NuGet packages |
| Unity Engine & Official `com.unity.*` Packages | `Packages/manifest.json`, `Assets/Packages/TextMesh Pro/` (excl. `Pixel Times/`) | Unity Technologies | Unity Software Terms / Unity Companion License | Engine, URP, Netcode, Input System, uGUI / TextMesh Pro resources and shaders |

---

## Verbatim License Texts

### 1. MTree (MIT License)

Source: `Library/PackageCache/com.warwlock.mtree@625bdc413eb1/LICENSE`

```text
MIT License

Copyright (c) 2025 Warwlock

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

### 2. FastNoiseLite (MIT License)

Source: `Assets/Scripts/ObjectSystem/Map/Tools/FastNoiseLite.cs` (lines 1–22)

```text
MIT License

Copyright(c) 2020 Jordan Peck (jordan.me2@gmail.com)
Copyright(c) 2020 Contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files(the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and / or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions :

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

### 3. Microsoft / .NET Foundation NuGet Packages (MIT License)

Applies to:
- `Microsoft.Bcl.AsyncInterfaces` 6.0.0
- `Microsoft.Bcl.TimeProvider` 8.0.0
- `System.Collections.Immutable` 6.0.0
- `System.ComponentModel.Annotations` 5.0.0
- `System.Threading.Channels` 8.0.0
- `System.Runtime.CompilerServices.Unsafe` 6.1.2 (`.nuspec`: `© Microsoft Corporation. All rights reserved.`, `MIT`; no standalone `LICENSE.TXT` shipped in folder)

Source: `Assets/Packages/Microsoft.Bcl.TimeProvider.8.0.0/LICENSE.TXT` (identical text in `Microsoft.Bcl.AsyncInterfaces.6.0.0/LICENSE.TXT`, `System.Collections.Immutable.6.0.0/LICENSE.TXT`, `System.ComponentModel.Annotations.5.0.0/LICENSE.TXT`, and `System.Threading.Channels.8.0.0/LICENSE.TXT`). Each of those five package folders also contains its own `THIRD-PARTY-NOTICES.TXT`.

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

### 4. Cysharp Packages: UniTask, R3, MemoryPack (MIT License)

Copyright notices confirmed from package metadata in repository:
- **UniTask** 2.5.10 (`Assets/Plugins/UniTask/package.json`): `author: Cysharp, Inc.`, `license: MIT`. (Standalone `LICENSE` file is not present in the vendored directory; add the upstream `LICENSE` from `Cysharp/UniTask` to confirm the exact copyright year line.)
- **R3** 1.3.1 (`Assets/Packages/R3.1.3.1/R3.nuspec`, `README.md`): `© Cysharp, Inc.`, `MIT`. (Standalone `LICENSE` file is not present in the NuGet folder.)
- **MemoryPack** 1.22.0 (`Assets/Packages/MemoryPack*.1.22.0/*.nuspec`, `README.md`): `© Cysharp, Inc.`, `MIT`. (Standalone `LICENSE` file is not present in the NuGet folder.)

Standard MIT License text (from `Library/PackageCache/com.warwlock.mtree@625bdc413eb1/LICENSE` body; replace copyright line per upstream package `LICENSE` files when vendored):

```text
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

### 5. SIL Open Font License, Version 1.1 (Inter, Source Code Pro, VT323)

Font copyright notices read directly from each `.ttf` file's `name` table:
- **Inter** (`Assets/Resources/UI/Fonts/Inter.ttf`): `Copyright 2016 The Inter Project Authors (https://github.com/rsms/inter)` — `https://openfontlicense.org`
- **Source Code Pro** (`Assets/Resources/UI/Fonts/SourceCodePro-Regular.ttf`): `© 2023 Adobe (http://www.adobe.com/), with Reserved Font Name ‘Source’` — `https://openfontlicense.org`
- **VT323** (`Assets/Packages/TextMesh Pro/Pixel Times/VT323-Regular.ttf`): `Copyright 2011, The VT323 Project Authors (peter.hull@oikoi.com)` — `http://scripts.sil.org/OFL`

License text source (verbatim from repository `Library/PackageCache`):
`Library/PackageCache/com.unity.render-pipelines.core@a871c6935568/Samples~/Common/TextMesh Pro/Resources/Fonts & Materials/Inter-LICENSE.txt`

```text
-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION AND CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by themselves.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
DEALINGS IN THE SOFTWARE.
```

---

### 6. WebPlus IBM MDA (CC BY-SA 4.0)

Attribution read directly from `Assets/Packages/TextMesh Pro/Pixel Times/web_ibm_mda.ttf` `name` table:
- Notice: `Outline (vector) version by VileR, 2020`
- Author / URL: `VileR` (`http://int10h.org`)
- License: `Creative Commons Attribution-ShareAlike 4.0 International` (`http://creativecommons.org/licenses/by-sa/4.0/`)

The full CC BY-SA 4.0 legal text is not bundled in this repository; see `https://creativecommons.org/licenses/by-sa/4.0/legalcode`.

---

### 7. Items Without Bundled License Text in Repository

- **PDollar Point-Cloud Gesture Recognizer** (`Assets/Scripts/Terminal/PDollar/`): `.meta` metadata identifies `packageName: PDollar Point-Cloud Gesture Recognizer` (`assetPath: Assets/Packages/PDollar/...`). No copyright header or license file is present in the source files; verify the exact license and required academic/author attribution from the original package before release.
- **Mimic prototype** (`Assets/Scripts/EntitySystem/Entities/Mimic/`): `.meta` metadata identifies `packageName: Mimic prototype` (`assetPath: Assets/Mimic/...`). No license file is present in the repository; verify the original Unity Asset Store terms before release.
- **NuGetForUnity** (`Assets/Plugins/NuGet/Editor/`): editor-only NuGet integration retained while `R3` and `MemoryPack` remain in `Assets/Packages/`. No license file is bundled in `Assets/Plugins/NuGet/`.

---

### 8. Unity Engine & Official `com.unity.*` Packages

Official Unity runtime packages (`com.unity.2d.sprite`, `com.unity.ide.visualstudio`, `com.unity.inputsystem`, `com.unity.netcode.gameobjects`, `com.unity.project-auditor`, `com.unity.project-auditor-rules`, `com.unity.render-pipelines.universal`, `com.unity.sdk.linux-x86_64`, `com.unity.toolchain.linux-x86_64-linux`, `com.unity.transport`, `com.unity.ugui`, built-in modules, and `Assets/Packages/TextMesh Pro/` resources/shaders) are governed by the Unity Software Terms and Unity Companion License (`https://unity3d.com/legal/licenses/unity_companion_license`).

Sample notice read from `Library/PackageCache/com.unity.ugui@9bb0eab91bef/LICENSE.md`:

```text
uGUI copyright © 2015 Unity Technologies

Licensed under the Unity Companion License for Unity-dependent projects (see https://unity3d.com/legal/licenses/unity_companion_license).

Unless expressly provided otherwise, the Software under this license is made available strictly on an “AS IS” BASIS WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED. Please review the license for details on these and other terms and conditions.
```

Transitive Unity package `com.unity.entities` (via `com.unity.netcode`) also includes `Unity.Core/Hashes/LICENSE-XXHASH` and `Unity.Core.Editor/Compression/lz4-1.9.1/LICENSE` inside `Library/PackageCache/`.
