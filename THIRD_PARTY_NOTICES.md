# Third-Party Notices

This document lists third-party code, packages, fonts, and assets currently retained in TheRavine.
The notices use the bundled fonts’ name tables, release licenses, the project manifest and existing source and package notices.

## Credits Summary

| Component | Source / Version | Copyright / Author | License | Role in Project |
|---|---|---|---|---|
| UniTask | `Assets/Plugins/UniTask/` (`com.cysharp.unitask` 2.5.10, trimmed) | Copyright (c) 2019 Yoshifumi Kawai / Cysharp, Inc. | [MIT](Assets/Plugins/UniTask/LICENSE) | Async/await runtime integration (`Linq`, `External`, and unused `Triggers` removed) |
| MTree | `com.warwlock.mtree` 1.2.0 (`625bdc413eb13fb576ed25783bbcc8852f2eb36a`) | Copyright (c) 2025 Warwlock | MIT | Tree baking (`TreeMeshBaker.cs`) and wind integration (`WindField.cs`, `WindZone.prefab`) |
| FastNoiseLite | `Assets/Scripts/ObjectSystem/Map/Tools/FastNoiseLite.cs` (v1.0.1) | Copyright (c) 2020 Jordan Peck & Contributors | MIT | Procedural noise generation |
| Inter | `Assets/Resources/UI/Fonts/Inter.ttf` | Copyright 2016 The Inter Project Authors (`https://github.com/rsms/inter`), Reserved Font Name `Inter` | [SIL OFL 1.1](docs/licenses/Inter-OFL.txt) | UI font |
| Source Code Pro | `Assets/Resources/UI/Fonts/SourceCodePro-Regular.ttf` | © 2023 Adobe (`http://www.adobe.com/`), Reserved Font Name `Source` | [SIL OFL 1.1](docs/licenses/SourceCodePro-OFL.txt) | Monospace UI / terminal font |
| VT323 | `Assets/Packages/TextMesh Pro/Pixel Times/VT323-Regular.ttf` | Copyright 2011, The VT323 Project Authors (`peter.hull@oikoi.com`) | [SIL OFL 1.1](docs/licenses/VT323-OFL.txt) | Bitmap-style display font |
| WebPlus IBM MDA | `Assets/Packages/TextMesh Pro/Pixel Times/web_ibm_mda.ttf` | Outline (vector) version by VileR, 2020 (`http://int10h.org`) | [CC BY-SA 4.0](docs/licenses/CC-BY-SA-4.0.txt) | Bitmap-style display font |
| PDollar Point-Cloud Gesture Recognizer | `Assets/Scripts/Terminal/PDollar/` | Asset Store `packageName: PDollar Point-Cloud Gesture Recognizer` (author/license not bundled in repo) | Original package terms unverified | Terminal gesture recognition adaptation |
| Mimic prototype | `Assets/Scripts/EntitySystem/Entities/Mimic/` | Asset Store `packageName: Mimic prototype` (author/license not bundled in repo) | Original package terms unverified | Mimic creature prototype asset/script |
| Unity Engine & Official `com.unity.*` Packages | `Packages/manifest.json`, `Assets/Packages/TextMesh Pro/` (excl. `Pixel Times/`) | Unity Technologies | Unity Software Terms / Unity Companion License | Engine, URP, Netcode, Input System, uGUI / TextMesh Pro resources and shaders |

---

## Verbatim License Texts

### 1. MTree (MIT License)

[Upstream LICENSE at the commit pinned in Packages/manifest.json](https://github.com/Warwlock/MTree/blob/625bdc413eb13fb576ed25783bbcc8852f2eb36a/LICENSE)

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

### 3. UniTask 2.5.10

The trimmed runtime ships with the [verbatim MIT license](Assets/Plugins/UniTask/LICENSE) from [release 2.5.10](https://github.com/Cysharp/UniTask/blob/2.5.10/LICENSE).

### 4. SIL Open Font License 1.1

Each linked file contains the full upstream notice and license. These copyright strings are transcribed from the bundled fonts.

- [Inter](docs/licenses/Inter-OFL.txt) — `Copyright 2016 The Inter Project Authors (https://github.com/rsms/inter)`. [Upstream at the revision in the font](https://github.com/rsms/inter/blob/66647c0bb/LICENSE.txt). The [project README](https://github.com/rsms/inter/blob/66647c0bb/README.md#license) designates “Inter” as a Reserved Font Name by Rasmus Andersson.
- [Source Code Pro](docs/licenses/SourceCodePro-OFL.txt) — `© 2023 Adobe (http://www.adobe.com/), with Reserved Font Name ‘Source’`. [Upstream release notice](https://github.com/adobe-fonts/source-code-pro/blob/release/LICENSE.md).
- [VT323](docs/licenses/VT323-OFL.txt) — `Copyright 2011, The VT323 Project Authors (peter.hull@oikoi.com)`. [Upstream notice](https://github.com/google/fonts/blob/main/ofl/vt323/OFL.txt).

### 5. WebPlus IBM MDA

`Outline (vector) version by VileR, 2020` — [The Ultimate Oldschool PC Font Pack](http://int10h.org/oldschool-pc-fonts/), version v2.2-2020-11. The project includes the TrueType font and a TextMesh Pro font asset with atlas and material.

[Creative Commons Attribution-ShareAlike 4.0 International](https://creativecommons.org/licenses/by-sa/4.0/) · [Full legal code](docs/licenses/CC-BY-SA-4.0.txt) · [Creative Commons source](https://github.com/creativecommons/creativecommons.org/blob/master/docroot/legalcode/by-sa_4.0.txt).

Retain attribution and the license link when sharing the font. Identify modifications and apply the ShareAlike terms to distributed adaptations of the font.

### 6. Asset Store packages

The project identifies **PDollar Point-Cloud Gesture Recognizer** and **Mimic prototype** by their package names. Their publisher notices and exact license terms are unverified. The project's own license does not grant rights to these third-party assets.

### 7. Unity Engine & Official `com.unity.*` Packages

Official Unity runtime packages (`com.unity.2d.sprite`, `com.unity.ide.visualstudio`, `com.unity.inputsystem`, `com.unity.netcode.gameobjects`, `com.unity.project-auditor`, `com.unity.project-auditor-rules`, `com.unity.render-pipelines.universal`, `com.unity.sdk.linux-x86_64`, `com.unity.toolchain.linux-x86_64-linux`, `com.unity.transport`, `com.unity.ugui`, built-in modules, and `Assets/Packages/TextMesh Pro/` resources/shaders) are governed by the Unity Software Terms and Unity Companion License (`https://unity3d.com/legal/licenses/unity_companion_license`).

Sample notice read from `Library/PackageCache/com.unity.ugui@9bb0eab91bef/LICENSE.md`:

```text
uGUI copyright © 2015 Unity Technologies

Licensed under the Unity Companion License for Unity-dependent projects (see https://unity3d.com/legal/licenses/unity_companion_license).

Unless expressly provided otherwise, the Software under this license is made available strictly on an “AS IS” BASIS WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED. Please review the license for details on these and other terms and conditions.
```
