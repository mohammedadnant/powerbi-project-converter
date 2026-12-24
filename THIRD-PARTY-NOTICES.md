# Third-party notices

Power BI Project Converter `v0.9.0-preview` is licensed under the MIT License (see [LICENSE](LICENSE)).

The self-contained `win-x64` package includes the **Microsoft .NET 10 runtime** (including the Windows Desktop/WPF runtime) published next to the application executables. It does not reference any third-party NuGet runtime packages, JavaScript libraries, command-line tools or AI/cloud SDKs. Power BI Desktop is **not** included or redistributed; the converter uses a separately installed, user-licensed copy.

## Microsoft .NET Runtime and Windows Desktop Runtime

- Components: .NET runtime, ASP.NET Core runtime libraries shipped as part of the .NET runtime pack, Windows Desktop (`Microsoft.WindowsDesktop.App`) runtime including WPF native DLLs, and related Microsoft assemblies included in the self-contained publish output (for example `System.*`, `Microsoft.*`, `PresentationFramework.*`, `WindowsBase.dll`, `wpfgfx_cor3.dll`, `PresentationNative_cor3.dll`, `D3DCompiler_47_cor3.dll`, `vcruntime140_cor3.dll`).
- Copyright: Microsoft Corporation and .NET Foundation contributors.
- License: MIT License for .NET and the .NET Foundation; Windows Desktop runtime components are distributed under the MIT License. Some bundled native/runtime files may carry their own Microsoft license terms included in the .NET runtime distribution.
- Source and license information:
  - https://github.com/dotnet/runtime/blob/main/LICENSE.TXT
  - https://github.com/dotnet/wpf/blob/main/LICENSE
  - https://dotnet.microsoft.com/platform/free
- The full text of the MIT License applicable to the project is in [LICENSE](LICENSE). The .NET runtime's own `LICENSE.TXT` and third-party notice files are available from the official .NET runtime source distribution and are not modified by this project.

## Microsoft Power BI Desktop

Power BI, Power BI Desktop and related marks are trademarks of Microsoft Corporation. This project is not affiliated with, endorsed by or sponsored by Microsoft. Power BI Desktop is installed and licensed separately by the user and is not part of this package. Its own license terms govern its use.

## Build-time only

The repository uses the .NET SDK and GitHub Actions (`actions/checkout`, `actions/setup-dotnet`, `actions/upload-artifact`) for building and CI. These are not redistributed in the application package.

## No warranty

This preview is provided "AS IS", without warranty of any kind, express or implied. See [LICENSE](LICENSE).
