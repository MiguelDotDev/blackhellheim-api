# Plan 035: Notificaciones y push (parte API)

- **Gancho**: `RepositorioPedidos.GuardarAsync` detecta que `Estado` cambió y, tras `SaveChanges` exitoso, llama a `IAvisoCambioPedido` dentro de `try/catch`. Es el único cambio en pedidos.
- **Cola**: `Channel` acotado en memoria; `ServicioNotificaciones` (segundo plano) escribe el aviso y, si el push está activo, lo envía. Al apagar drena lo pendiente.
- **Idempotencia**: índice único filtrado `(PedidoId, Tipo)`.
- **Push**: puerto `IEnvioNotificaciones` (constitución VII); adaptador `EnvioWebPush` con `Lib.Net.Http.WebPush` 3.3.1 (MIT; su única dependencia en .NET moderno, `Lib.Net.Http.EncryptedContentEncoding`, también MIT). Sin registros del `HttpClient` (la URL es secreta) y sin redirecciones.
- **Concurrencia de suscripciones**: un lote SQL transaccional con `sp_getapplock` por usuaria; índice único sobre el SHA-256 del endpoint.
- **Configuración**: `Notificaciones__PushActivo`, `Notificaciones__Vapid__ClavePublica`, `Notificaciones__Vapid__ClavePrivada`, `Notificaciones__Vapid__Asunto` (`mailto:` o `https://`). Incompleta o inválida: push apagado con un aviso en el registro, sin impedir el arranque.
- **Carga del push**: JSON `{ id, tipo, titulo, texto, pedidoId }`; TTL 24 h.
- Sin cambios en Azure ni en el despliegue.
