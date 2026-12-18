# Display Profiles

**Perfiles de imagen para notebooks y monitores externos en Windows.**

Guarda una configuración para trabajar, otra para jugar y otra para leer de noche. Cambia de perfil desde la bandeja, con un atajo o al abrir una aplicación.

![Inicio de Display Profiles con el tema OLED y datos simulados](docs/vistas/inicio.png)

## Primeros pasos

1. Descarga el archivo **Portable.zip** de la [última versión publicada](https://github.com/MDFKNGKukis/DisplayProfiles/releases/latest) para Windows x64. Mientras el proyecto esté en revisión, solo las personas autorizadas tendrán acceso al repositorio y sus borradores.
2. Extrae toda la carpeta en una ubicación de tu usuario. Abre **DisplayProfiles.exe**. El entorno .NET está incluido.
3. Selecciona tu pantalla en la esquina superior derecha. Crea un perfil con **Nuevo perfil** y elige los ajustes que quieres recordar.
4. Mueve los controles con la vista previa en vivo activada. **Guardar** conserva el perfil y recupera la imagen anterior. **Guardar y aplicar** lo deja activo.

Puedes probar un perfil guardado durante 15 segundos. Al pulsar **Revertir** o dejar pasar el tiempo, la aplicación intenta recuperar la imagen anterior. Consulta la [guía de uso y recuperación](docs/LEEME-portable.txt).

## Compatibilidad

| Pantalla o salida | Ajustes disponibles según el controlador |
| --- | --- |
| Notebook | Brillo de Windows, gamma, contraste, calidez y canales RGB por software en SDR compatible. |
| Monitor externo | Brillo, contraste, ganancias RGB y otros controles que el monitor exponga por DDC/CI. |
| NVIDIA | Digital Vibrance en las salidas compatibles. |
| AMD | Saturación, tono, contraste y otros controles del controlador. La temperatura AMD se conserva en paneles internos compatibles. |

En equipos híbridos importa la GPU que controla la salida seleccionada. En el Lenovo Legion Y25-25, activa DDC/CI, desactiva el modo de juego y selecciona **Usuario** en Temperatura de color antes de modificar las ganancias RGB. Después actualiza la lectura. En otros modelos las opciones dependen del fabricante.

## Personalización y acceso rápido

- **Mis perfiles** permite editar, marcar favoritos, duplicar e importar o exportar perfiles.
- **Reglas y atajos** permite asociar perfiles a aplicaciones y restaurar los ajustes anteriores al salir.
- **Preferencias** incluye cuatro temas, colores de fondo y acento personalizables, y sensibilidad de desplazamiento.
- **Apoyar y actualizar** reúne la búsqueda manual de versiones, el enlace al proyecto y los aportes voluntarios.

![Preferencias de color de Display Profiles](docs/vistas/colores.png)

## Actualizaciones y privacidad

La versión 2.0.0 incorpora un actualizador para las siguientes versiones compatibles. En **Apoyar y actualizar**, pulsa **Buscar actualizaciones**. Cuando haya una versión estable pública con un paquete firmado compatible, podrás elegir **Actualizar y reiniciar**. El paquete pequeño reutiliza el entorno .NET. Para instalar por primera vez o cambiar de entorno, utiliza el portable completo.

La app guarda perfiles y registros en `%LOCALAPPDATA%\DisplayProfiles`. Al consultar versiones se conecta a GitHub sin enviar tus perfiles. Los botones de GitHub y PayPal abren el navegador. Lee los [detalles de las actualizaciones](docs/Actualizaciones.md) y la [guía de aportes](docs/Donaciones.md).

## Informar de un problema

Abre un [reporte](https://github.com/MDFKNGKukis/DisplayProfiles/issues/new/choose) con tu versión de Windows, versión de la app, GPU, tipo de conexión y pasos para reproducirlo. Oculta nombres de usuario, números de serie y rutas personales. Para un problema de seguridad, consulta [SECURITY.md](SECURITY.md).

## Desarrollo

El proyecto usa C#, .NET 10 y WPF en Windows x64. El script `scripts/Build.ps1` prepara el SDK, compila, ejecuta pruebas con dispositivos simulados y genera el portable local. Consulta [cómo preparar una versión](docs/Actualizaciones.md).

Los componentes de terceros se describen en [Licencias y procedencia](docs/Licencias.md). La licencia del código propio queda pendiente de elección por su autor.
