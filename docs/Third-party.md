# Third-party software and references

## Included in the portable build

Display Profiles ships with the .NET 10 runtime for Windows x64, WPF and Windows Forms. The `licenses` folder contains the original notices.

| Component | Terms and source | Included files |
| --- | --- | --- |
| Microsoft .NET for Windows | [Microsoft licensing information](https://github.com/dotnet/core/blob/main/license-information.md) and [SDK 10.0.405](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), Microsoft .NET Library terms | `Microsoft.NET-Library.txt`, `Microsoft.NET-ThirdPartyNotices.txt` |
| [Microsoft.NETCore.App.Runtime.win-x64 10.0.16](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.win-x64/10.0.16) | MIT and third-party notices | `NETCore-LICENSE.txt`, `NETCore-ThirdPartyNotices.txt` |
| [Microsoft.WindowsDesktop.App.Runtime.win-x64 10.0.16](https://www.nuget.org/packages/Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16) | MIT, .NET Foundation and contributors | `WindowsDesktop-LICENSE.txt` |
| [System.Management 10.0.16](https://www.nuget.org/packages/System.Management/10.0.16) and [System.CodeDom 10.0.16](https://www.nuget.org/packages/System.CodeDom/10.0.16) | © Microsoft Corporation. All rights reserved. MIT. Used for local WMI access. | MIT text in `NETCore-LICENSE.txt`, notices in `System.Management-ThirdPartyNotices.txt` and `System.CodeDom-ThirdPartyNotices.txt` |

The portable folder keeps .NET separate so compatible updates can reuse the runtime. Display controls rely on Windows libraries including Dxva2 and User32, and on installed graphics drivers. The package excludes these system libraries, the GPU drivers and their SDKs.

## NVIDIA color controls

The installed driver provides `nvapi64.dll`. The [public NVAPI table](https://github.com/NVIDIA/nvapi/blob/main/nvapi_interface.h) identifies initialization and display detection functions. The desktop Digital Vibrance extensions are absent from that table. The identifiers for `GetDVCInfoEx` (`0x0E45002D`) and `SetDVCLevelEx` (`0x4A82C2B1`) were cross-checked against [jNizM's NVIDIA_NvAPI](https://github.com/jNizM/NVIDIA_NvAPI/blob/master/src/Class_NvAPI.ahk) and [falahati's NvAPIWrapper](https://github.com/falahati/NvAPIWrapper/blob/master/NvAPIWrapper/Native/Helpers/FunctionId.cs).

## Development and research

- The SDK bootstrap checks SHA-512 against the pinned version and [official .NET metadata](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json). Restore uses NuGet.org and may cache [Microsoft.NET.ILLink.Tasks](https://www.nuget.org/packages/Microsoft.NET.ILLink.Tasks/10.0.16) and [Microsoft.AspNetCore.App.Runtime.win-x64](https://www.nuget.org/packages/Microsoft.AspNetCore.App.Runtime.win-x64/10.0.16), both MIT. The application does not start a web server.
- [ControlMyMonitor 1.43](https://www.nirsoft.net/utils/control_my_monitor.html), © 2017–2026 Nir Sofer, was used for local diagnostics. Its own license restricts sales, commercial bundling and modified redistribution.
- [Lenovo Display Control Center / Artery 3.0.32161.0](https://support.lenovo.com/us/en/downloads/ds547236-lenovo-display-control-center-artery) is proprietary Lenovo software. Three configuration files were consulted for interoperability. See [Lenovo license information](https://support.lenovo.com/us/en/solutions/LNVO-EULA).
- Microsoft, Lenovo and VESA documentation and the projects above were used as references. No diagnostic tools or code from those projects are bundled with the app.

This inventory covers external components. It grants no additional license to the Display Profiles source code.
