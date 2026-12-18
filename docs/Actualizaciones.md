# Actualizaciones de Display Profiles

## Para usar la app

1. Instala la versión 2.0.0 o posterior extrayendo el portable completo. Si todavía usas una versión 1.x, ciérrala desde la bandeja antes de abrir la nueva carpeta.
2. Entra en **Apoyar y actualizar → Buscar actualizaciones**. La aplicación consulta la [última versión estable](https://github.com/MDFKNGKukis/DisplayProfiles/releases/latest) de GitHub únicamente cuando lo solicitas.
3. Si hay un paquete compatible, revisa la versión y el tamaño. Pulsa **Actualizar y reiniciar** y confirma. Guarda antes tus cambios y finaliza las reglas activas.
4. Si cambia el entorno de ejecución, el propio actualizador o alguna dependencia externa, descarga el portable completo cuando lo indique la publicación.

La consulta no utiliza credenciales de GitHub. Durante la revisión privada y mientras solo haya borradores, GitHub no ofrece versiones al actualizador. Los responsables autorizados pueden ver los borradores abriendo el proyecto en el navegador.

## Qué cambia en el disco

El paquete firmado contiene el ejecutable, las dos bibliotecas de la aplicación y el descriptor de dependencias. El actualizador verifica la versión, la firma, el entorno de ejecución y las huellas SHA-256 de los archivos. Deja una copia de la versión anterior en la carpeta `.previous-…`. Si falla el reemplazo, intenta restaurar los archivos anteriores. Una interrupción de energía o del proceso puede requerir extraer de nuevo el portable completo.

Las preferencias se guardan por separado en `%LOCALAPPDATA%\DisplayProfiles`. Cierra la app antes de respaldar esa carpeta. Conserva la carpeta de la versión anterior hasta comprobar que la nueva funciona en tu equipo.

## Preparar una publicación

El propietario que firma las entregas necesita Windows x64 y la cuenta local con la que se generó la clave. La clave privada está protegida por Windows en `%LOCALAPPDATA%\DisplayProfiles-Publisher\DisplayProfiles.key`. El archivo público `UpdateKey.txt` permite verificar las firmas. **Nunca subas la clave privada a GitHub**. Un cambio de cuenta o de PC puede impedir que se recupere. Guarda una copia de seguridad del perfil de Windows antes de migrar. Si se pierde, distribuye un nuevo portable completo con otra clave pública.

1. Cambia la versión en `Directory.Build.props` siguiendo el formato de tres números, por ejemplo `2.0.1`. Documenta los cambios en `CHANGELOG.md`.
2. Ejecuta `scripts/Build.ps1 -SignUpdate` en Windows PowerShell. El script prepara el SDK local, compila, ejecuta las pruebas básicas y crea ambos archivos en `dist/vX.Y.Z`. El modo sin `-SignUpdate` sirve para compilar sin clave privada.
3. Prueba el portable y verifica que el entorno, las dependencias y el actualizador sean compatibles con la entrega anterior. Para probar el reemplazo aislado utiliza `tests/Installer.ps1 -Old <carpeta anterior> -New <carpeta nueva> -Package <zip firmado>`. El script ejecuta una copia en diagnostics y comprueba firma, recuperación y versión.
4. Crea un borrador en GitHub → Releases con etiqueta `vX.Y.Z`. Adjunta el portable completo para instalaciones nuevas. Adjunta `DisplayProfiles-Update-win-x64.zip` con ese nombre exacto solo cuando sea compatible. GitHub genera los dos archivos de fuentes automáticamente al publicar.
5. Revisa el borrador y prueba las descargas. Publicar una versión y cambiar la visibilidad del repositorio son acciones independientes.

El actualizador usa la [API de versiones de GitHub](https://docs.github.com/en/rest/releases/releases) y los [archivos adjuntos de una versión](https://docs.github.com/en/rest/releases/assets). Consulta también la [guía para gestionar versiones](https://docs.github.com/en/repositories/releasing-projects-on-github/managing-releases-in-a-repository).
