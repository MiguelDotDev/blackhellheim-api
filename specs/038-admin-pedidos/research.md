# Investigación 038

| Tema | Decisión | Motivo / alternativas |
|---|---|---|
| Venta | Solo `Entregado` | Constitución IX; cambiarlo exige enmendarla. |
| Compra | `Pagado` en adelante, sin `Cancelado` ni `Reembolsado` | Cobro vigente. Contar `PendientePago` inflaría con intentos abandonados. |
| Importe | `totalMxn`, con envío | Es lo cobrado. Alternativa: `subtotalMxn`. |
| Lista de compras por código | Filtros `codigo` y `soloCompras` en `GET /admin/pedidos` | Una sola lista paginada. Alternativas: ruta `/admin/ventas/codigos/{codigo}/compras` (duplica) o que `codigo` oculte estados sin decirlo. |
| Clienta en la lista | `clienteId` (Guid de la cuenta) | Permite agrupar sin exponer correo ni nombre. Alternativas: correo (dato personal) o nada. |
| Domicilio | Solo en detalle y respuesta de `entregar` | Minimización. |
| `metodoEnvioId` | No se publica | Es el identificador de Printful; basta el nombre. |
| Ventas por código | Todos los códigos, sin paginar | Los crea la administradora a mano; así un código sin ventas aparece en cero y la web lo localiza. |
| Sumas | Una consulta agrupada por (código, estado); global y por código salen de ella | Cifras coherentes entre sí; sin pedidos, cero (no nulo). |
| Fecha de entrega | `actualizadoUtc`; sin columna nueva | `Entregado` no tiene transiciones de salida. Alternativa: `EntregadoUtc` con migración. |
| Repetir `entregar` | `409` | Pedido por el encargo: solo válido desde `Enviado`. |
| Concurrencia | `Estado` ya es token; si `GuardarAsync` devuelve false → `409` `conflicto` | Sin reintentos. |
| Parámetro no convertible (`pagina=x`, `soloCompras=x`) | `400` sin cuerpo | Límite conocido del enlazador (HU-34). |
| Atajo para llegar a `Enviado` | Ninguno | Las pruebas usan `MarcarPagado`, `IniciarProduccion` y `Enviar`. |

## Decisiones que necesitan aprobación
| # | Pregunta | Propuesta | Alternativa y efecto |
|---|---|---|---|
| A1 | ¿«Venta» = solo `Entregado`, con importe `totalMxn` (con envío)? | Sí | Sin envío: sumar `subtotalMxn`. Otro estado: enmendar la constitución IX. |
| A2 | ¿Compras = `Pagado`, `EnProduccion`, `Enviado`, `Entregado`? | Sí | Solo entregadas: la lista estaría vacía en producción. |
| A3 | ¿La lista identifica a la clienta solo por `clienteId`? | Sí | Añadir correo (en lista o solo en detalle). Hoy el detalle tampoco lo trae. |
| A4 | ¿Filtro `soloCompras` además de `codigo`? | Sí | Ruta propia por código. |
| A5 | ¿`porCodigo` sin paginar? | Sí | Paginar y añadir filtro por código. |
| A6 | ¿Sin columna `EntregadoUtc`? | Sí | Migración y una tarea `[DB]`. |
| A7 | ¿Sin registro de quién marcó la entrega? | Sí | Tabla o columna de auditoría con migración. |
