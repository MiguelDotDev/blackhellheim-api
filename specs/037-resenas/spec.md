# Especificación 037: Reseñas con estrellas y comentarios (HU-37, parte API)

**Historia**: HU-37 · **Sprint**: 10 · **Rama**: `sprint/10` · **Componente**: BE DB
**Entrada**: «Como cliente, quiero reseñas con estrellas y comentarios. Criterio: solo compradoras verificadas reseñan; la administradora puede ocultar contenido.»

## Historias de usuario

1. Cualquiera ve las reseñas de una playera publicada, con promedio, total y distribución.
2. Con sesión y habiendo comprado el diseño, creo o reemplazo mi reseña; puedo verla y borrarla.
3. Como administradora, veo las reseñas y puedo ocultarlas y volver a mostrarlas.

## Requisitos

- **RF-001**: Una reseña por usuaria y diseño: `estrellas` entero de 1 a 5; `comentario` opcional de hasta 1000 caracteres; `alias` opcional de hasta 40, sin `@`. Ambos textos se recortan (vacío = nulo) y se guardan tal cual: el HTML no se interpreta y la web lo muestra como texto. Fuera de regla: 400.
- **RF-002**: `GET /catalogo/playeras/{slug}/resenas` es pública, paginada (`pagina` ≥ 1; `tamano` 1 a 50, por omisión 10), de la más reciente a la más antigua por fecha de alta, e incluye el resumen de todas las visibles.
- **RF-003**: `PUT`, `GET` y `DELETE .../resenas/mia` exigen sesión (401). La usuaria sale del token.
- **RF-004**: Solo reseña una compradora verificada (RF-008); si no, 403 `compra_requerida`.
- **RF-005**: Diseño inexistente, no publicado o sin variantes activas: 404 con el mensaje del catálogo, en la lista, en el alta y en `GET mia`. La reseña se conserva y reaparece al republicar.
- **RF-006**: `PUT` crea o reemplaza (204). `DELETE` responde siempre 204, exista o no el diseño o la reseña. `GET mia` sin reseña: 404.
- **RF-007**: El `PUT` admite 10 intentos por minuto y usuaria; después, 429 con `retryAfter`.
- **RF-008**: **Compradora verificada** = tiene un pedido con ese diseño en estado `Pagado`, `EnProduccion`, `Enviado` o `Entregado` (no `PendientePago`, `Cancelado` ni `Reembolsado`). Se comprueba al escribir. **Debe endurecerse a `Entregado` cuando exista HU-32**: hoy `Enviado` es inalcanzable, así que nadie podría reseñar en producción.
- **RF-009**: La administradora (rol Administrador) lista las reseñas y las oculta o muestra (idempotente). Una oculta no sale en la lista pública ni cuenta en el resumen; la autora la sigue viendo en `GET mia` con `oculta: true`.
- **RF-010**: Ocultar no se puede evadir: reemplazar una oculta la deja oculta, y borrarla elimina su texto y alias pero recuerda la marca, de modo que una reseña nueva nace oculta.
- **RF-011**: Nunca se expone el correo ni el id de la usuaria. Se muestra el `alias`; sin él, «Compradora verificada». No hay nombre de pila en la cuenta y el destinatario del envío puede ser otra persona.
- **RF-012**: Carrito, pedidos y pago no cambian.

## Limitaciones

- Un reembolso o cancelación posterior no retira la reseña ya escrita; la administradora puede ocultarla.
- El alias es libre: no se verifica que sea el nombre real ni se filtra contenido; para eso está ocultar.
- No hay consulta de «¿puedo reseñar?»: la web lo sabe por el 403 del `PUT`.
- Ocultar y mostrar no registran quién ni cuándo.
- Un tipo JSON equivocado (`"4"`, `4.5`) o un cuerpo mal formado responde 400 sin ProblemDetails: es el comportamiento del enlazador en toda la API.
- Dos reseñas del mismo diseño pueden mostrar el mismo alias.

## Criterios de éxito

- **CE-001**: Dos o más `PUT` simultáneos de la misma usuaria dejan una fila y ninguno falla (SQL Server real).
- **CE-002**: La migración se aplica sobre una base con datos sin modificar tablas existentes.
