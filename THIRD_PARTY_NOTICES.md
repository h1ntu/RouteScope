# Сторонние материалы / Third-party notices

**RouteScope.** Только собственный код и материалы проекта распространяются по MIT (`LICENSE`). Лицензия проекта **не** распространяется на все байты готового Windows EXE. / The project's MIT license covers its own work, not every byte of the self-contained executable.

**SilentBless.** При разработке изучался [SilentBless/stalzone-tunnel-switcher v1.1.0](https://github.com/SilentBless/stalzone-tunnel-switcher/tree/v1.1.0). RouteScope не требует установки SilentBless Tunnel Switcher и не ссылается на его исполняемые файлы или библиотеки. Исходное уведомление MIT сохранено: `src/LICENSE.txt` в исходниках, `LICENSE-SilentBless.txt` в ZIP. / The original MIT notice is retained in the source tree, embedded resource and release archive.

## Windows x64 ZIP

Начиная с 3.2.1 все документы ниже находятся в папке `Documents/` рядом с EXE. / From 3.2.1 onward, all documents listed below are in `Documents/` beside the executable.

| Что входит / Component | Лицензии и уведомления в архиве / ZIP files |
| --- | --- |
| RouteScope | `LICENSE` |
| SilentBless attribution | `LICENSE-SilentBless.txt` |
| Microsoft.NETCore.App.Runtime.win-x64 | `LICENSE-Runtime.txt`, `THIRD-PARTY-NOTICES.TXT`; see the native exceptions below |
| Microsoft.WindowsDesktop.App.Runtime.win-x64 | `LICENSE-Desktop.txt`, `NOTICE-WPF.txt`, `NOTICE-WinForms.txt`; see the native exceptions below |
| NativeAOT code linked into the separate launch component | `LICENSE-NativeAOT.txt`, `THIRD-PARTY-NOTICES-NativeAOT.txt`, from Microsoft.NETCore.App.Runtime.NativeAOT.win-x64. The build tool notice is included separately as `NOTICE-ILCompiler.txt` |
| Windows single-file .NET runtime and specific WPF native files | `MICROSOFT-DOTNET-LIBRARY.htm` |
| WPF's `D3DCompiler_47_cor3.dll` | `MICROSOFT-WINDOWS-SDK.md` |

По [перечню Microsoft](https://github.com/dotnet/core/blob/main/license-information-windows.md), [условия .NET Library](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm) применяются к среде выполнения, включённой в Windows single-file EXE, и в том числе к `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll` и `wpfgfx_cor3.dll`. Для `D3DCompiler_47_cor3.dll` действуют [условия Windows SDK](https://learn.microsoft.com/en-us/legal/windows-sdk/license). Имена в таблице относятся к комплекту, подготовленному новым упаковщиком; они не описывают содержимое старых ZIP.

The component map above identifies Microsoft's exceptions to the source/package MIT notices. An executable can contain these files even when they are not visible beside it. WPF/WinForms notices accompany the matching Windows Desktop distribution; their inclusion does not mean every sample or asset mentioned in them is part of RouteScope. `LICENSE-SOURCES.json` records where the staged notices came from; `SHA256SUMS.txt` covers every other packaged file.

**Перед распространением / Before redistribution.** Сохраняйте уведомления вместе с приложением. Microsoft устанавливает дополнительные условия распространения, в том числе в §3.a.ii .NET Library и §2.a.ii Windows SDK. Распространитель должен обеспечить согласие применимых получателей на условия, защищающие соответствующий код не слабее условий Microsoft. Наличие этих файлов, их хешей или ссылки в README само по себе **не фиксирует согласие**. / The distributor must address the applicable redistribution and end-user agreement requirements; bundling notices does not obtain assent. See the canonical terms above. No additional restrictions are imposed here on RouteScope's own MIT source.

Права на названия STALZONE, Steam и EXBO принадлежат их правообладателям. / These names belong to their respective owners; no endorsement is implied.
