# Especificación 035: Bandeja de notificaciones y push (HU-35, parte API)

**Historia**: HU-35 · **Sprint**: 10 · **Rama**: `sprint/10` · **Componente**: BE DB
**Entrada**: «Como cliente, quiero una bandeja de notificaciones y avisos push. Criterio: un cambio de estado crea el aviso en la bandeja y llega como push a Android si hay permiso.»

## Historias de usuario

1. Cuando mi pedido cambia de estado, aparece un aviso en mi bandeja.
2. Con sesión veo mis avisos, cuántos no he leído, y marco uno o todos como leídos.
3. Si doy permiso en mi dispositivo, el aviso llega además como push.

## Requisitos

- **RF-001**: Se crea un aviso cuando un pedido guardado cambia a `Pagado`, `EnProduccion`, `Enviado`, `Entregado`, `Cancelado` o `Reembolsado`. Uno por pedido y estado (índice único). `PendientePago` no avisa.
- **RF-002**: El aviso tiene tipo (nombre del estado), título, texto plano sin HTML, `pedidoId` opcional, `creadaUtc` (momento del cambio) y `leidaUtc`. Nunca lleva domicilio, nombre, importes ni datos de pago.
- **RF-003**: Avisar no puede romper ni retrasar el cambio de estado: tras guardar el pedido solo se encola en memoria; un segundo plano escribe y envía. Cualquier fallo se registra y no se propaga.
- **RF-004**: `GET /notificaciones?pagina&tamano&soloNoLeidas`: sesión; `pagina` ≥ 1; `tamano` 1 a 50, por omisión 20; más recientes primero. `total` respeta el filtro; `noLeidas` cuenta todas las no leídas.
- **RF-005**: `POST /notificaciones/{id}/leer` responde 204, idempotente (conserva la primera fecha). Ajena o inexistente: 404. `POST /notificaciones/leer-todas`: 204.
- **RF-006**: `POST /notificaciones/push/suscripcion` (204) guarda `endpoint`, `p256dh` y `auth`. Idempotente por endpoint; si otra cuenta registra el mismo endpoint (mismo navegador), pasa a ella. Máximo 5 por usuaria: la sexta desplaza a la registrada hace más tiempo.
- **RF-007**: El endpoint debe ser `https`, puerto 443, sin credenciales y de un servicio de push conocido (FCM, Mozilla, Apple, Windows), porque el servidor hace peticiones a esa URL. `p256dh`: base64url de 65 bytes que empieza en 0x04; `auth`: base64url de 16 bytes. Si no: 400.
- **RF-008**: `DELETE /notificaciones/push/suscripcion` con `{ endpoint }` quita la mía; 204 exista o no.
- **RF-009**: `GET /notificaciones/push/clave-publica` devuelve la clave VAPID pública; 404 si el push está apagado o mal configurado. Las suscripciones se aceptan igualmente.
- **RF-010**: El envío está apagado por omisión (`Notificaciones__PushActivo=false`). Un 404/410 del servicio borra esa suscripción; otro fallo solo se registra. No hay reintentos de push.
- **RF-011**: Las claves VAPID viven solo en configuración o secretos. Ni las claves ni los endpoints se escriben en los registros.
- **RF-012**: Borrar la usuaria borra sus avisos y suscripciones. Pago, pedidos, Printful, carrito y catálogo no cambian de comportamiento.

## Retención

Los avisos se conservan mientras exista la cuenta. Propuesta pendiente de aprobar: purgar los de más de 180 días. **No se implementa purga programada.** Las suscripciones se borran al cancelar, al caducar (404/410), al ser desplazadas o con la cuenta.

## Limitaciones

- La cola vive en memoria: si el proceso muere entre guardar el pedido y escribir el aviso, o la base sigue caída tras los reintentos, ese aviso se pierde (queda en el registro si hubo error). Una garantía total exigiría outbox y consumidor propio.
- No se generan avisos retroactivos para cambios anteriores a la publicación.
- Hoy solo ocurren en producción `Pagado` (webhook) y `Entregado` (administradora, desde `Enviado`, que aún es inalcanzable sin HU-32). Los demás estados quedan cubiertos cuando se guarden por `IRepositorioPedidos.GuardarAsync`.
- El push a Android del criterio de aceptación **no está cumplido** hasta que la web registre el service worker y se configuren las claves.

## Criterios de éxito

- **CE-001**: Repetir el mismo cambio de estado deja un solo aviso (SQL Server real).
- **CE-002**: Con la escritura de avisos rota o colgada, el webhook de pago responde éxito y el pedido queda `Pagado`.
- **CE-003**: La migración se aplica y revierte sobre una base con datos sin tocar tablas existentes.
- **CE-004**: Altas simultáneas de suscripciones no dan 500, no duplican y no pasan de 5.
