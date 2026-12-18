# Aportes voluntarios a Display Profiles

En **Apoyar y actualizar → Donaciones voluntarias** puedes ver el destino antes de pulsar **Donar con PayPal**. El botón abre la página de pago en el navegador predeterminado. Allí puedes revisar el importe, la moneda y el destinatario. Abrir la página no confirma un pago.

## Privacidad

La aplicación envía al navegador únicamente la dirección pública del enlace de pago. No añade datos del equipo, identificadores de perfiles, correo, importes ni parámetros de seguimiento. No almacena credenciales ni recibe confirmaciones de los pagos.

El enlace usa un identificador de PayPal y no incluye el nombre ni el correo del destinatario. PayPal puede mostrar datos del titular según el tipo de cuenta, la configuración y la operación. Consulta el [aviso de privacidad de PayPal](https://www.paypal.com/cl/legalhub/paypal/privacy-full?locale.x=es_CL). Antes de difundir el enlace, revisa la página en una ventana privada, así como los datos de contacto que PayPal emplea en las transacciones y recibos.

## Para quien mantiene el proyecto

- El enlace público se incorpora al compilar desde `PayPal.txt` en la raíz del proyecto. El destino de esta versión permanece fijo aunque se edite el archivo junto al ejecutable. Para sustituirlo hay que cambiar el archivo fuente y volver a compilar. Solo las compilaciones con el recurso vacío leen la copia local.
- Esta edición acepta enlaces HTTPS de pago directo en `www.paypal.com/ncp/payment/` y botones alojados de donación. Rechaza dominios distintos, enlaces de perfil, fragmentos y parámetros adicionales. [Documentación de enlaces de pago](https://developer.paypal.com/payment-links-buttons/troubleshooting/).
- El archivo `.github/FUNDING.yml` contiene el mismo enlace. Si publicas el proyecto, conserva la carpeta `.github` en la raíz del repositorio y activa los patrocinios en los ajustes de GitHub. Consulta la [guía de GitHub](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/displaying-a-sponsor-button-in-your-repository).
- Para cambiar de destinatario, actualiza ambos archivos y comprueba la coincidencia del enlace. No incluyas datos de acceso ni claves privadas en el repositorio.