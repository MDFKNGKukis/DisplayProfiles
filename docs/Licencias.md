# Licencias y procedencia

## Componentes del ejecutable

Display Profiles usa .NET 10 para Windows x64, WPF y Windows Forms. El ejecutable incluye el entorno de ejecución. Para conservar los avisos originales, se entrega la carpeta `licencias` junto a él.

| Componente | Procedencia y licencia | Texto incluido |
|---|---|---|
| Distribución de Microsoft .NET para Windows | [Información de licencias de Microsoft](https://github.com/dotnet/core/blob/main/license-information.md) y [SDK 10.0.405](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), términos de Microsoft .NET Library | `Microsoft.NET-Library.txt`, `Microsoft.NET-ThirdPartyNotices.txt` |
| [Microsoft.NETCore.App.Runtime.win-x64 10.0.16](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.win-x64/10.0.16) | El paquete contiene la licencia MIT y avisos de terceros | `NETCore-LICENSE.txt`, `NETCore-ThirdPartyNotices.txt` |
| [Microsoft.WindowsDesktop.App.Runtime.win-x64 10.0.16](https://www.nuget.org/packages/Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16) | El paquete contiene la licencia MIT de .NET Foundation y colaboradores | `WindowsDesktop-LICENSE.txt` |
| [System.Management 10.0.16](https://www.nuget.org/packages/System.Management/10.0.16) y [System.CodeDom 10.0.16](https://www.nuget.org/packages/System.CodeDom/10.0.16) | © Microsoft Corporation. All rights reserved. Licencia MIT. El acceso local a WMI utiliza estos componentes de .NET. | Texto MIT en `NETCore-LICENSE.txt`, avisos en `System.Management-ThirdPartyNotices.txt` y `System.CodeDom-ThirdPartyNotices.txt` |

El portable se distribuye como una carpeta de archivos independientes para reutilizar .NET entre actualizaciones. Las funciones de monitor usan bibliotecas del sistema operativo, entre ellas Dxva2 y User32. Estas bibliotecas ya forman parte de Windows y no se distribuyen con la aplicación.

## Interfaz de color de NVIDIA

La biblioteca `nvapi64.dll` procede del controlador instalado en el equipo. El paquete portable no distribuye el controlador, el SDK de NVIDIA ni código de los proyectos de referencia.

La [tabla pública de NVAPI](https://github.com/NVIDIA/nvapi/blob/main/nvapi_interface.h) permite identificar funciones de inicialización y detección de pantalla. Las extensiones Digital Vibrance Control (DVC) usadas para leer y escribir el ajuste de escritorio no figuran en esa tabla. Los identificadores de `GetDVCInfoEx` (`0x0E45002D`) y `SetDVCLevelEx` (`0x4A82C2B1`) se contrastaron en [NVIDIA_NvAPI de jNizM](https://github.com/jNizM/NVIDIA_NvAPI/blob/master/src/Class_NvAPI.ahk) y [NvAPIWrapper de falahati](https://github.com/falahati/NvAPIWrapper/blob/master/NvAPIWrapper/Native/Helpers/FunctionId.cs).

## Herramientas de desarrollo e investigación

- El SDK local se verifica con SHA-512 contra los [metadatos oficiales de la rama 10.0](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json). La restauración usa NuGet.org y puede descargar [Microsoft.NET.ILLink.Tasks](https://www.nuget.org/packages/Microsoft.NET.ILLink.Tasks/10.0.16) y [Microsoft.AspNetCore.App.Runtime.win-x64](https://www.nuget.org/packages/Microsoft.AspNetCore.App.Runtime.win-x64/10.0.16). Ambos paquetes declaran MIT. Su presencia en la caché de compilación no implica que se ejecute un servidor web.
- [ControlMyMonitor 1.43](https://www.nirsoft.net/utils/control_my_monitor.html), © 2017–2026 Nir Sofer. Es una utilidad gratuita con licencia propia. El archivo `tools/cmm/readme.txt` contiene las condiciones originales, incluidas las restricciones de venta, incorporación a productos comerciales y redistribución modificada. Solo se usó para diagnóstico local.
- [Lenovo Display Control Center / Artery 3.0.32161.0](https://support.lenovo.com/us/en/downloads/ds547236-lenovo-display-control-center-artery) es software propietario de Lenovo. Se consultaron tres archivos de configuración del instalador oficial. La carpeta de investigación está separada del código y de la entrega portable. Se aplican los términos del fabricante. Lenovo mantiene un [índice de información sobre licencias](https://support.lenovo.com/us/en/solutions/LNVO-EULA).
- La documentación técnica de Microsoft, Lenovo y VESA y los proyectos abiertos consultados son referencias de interoperabilidad. No se incorporó código fuente de esas herramientas de diagnóstico ni se distribuyen sus ejecutables.

Este inventario identifica los componentes externos. No concede una licencia adicional sobre el código propio de Display Profiles.
