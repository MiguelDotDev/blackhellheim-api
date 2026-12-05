# Especificación 036: Lista de deseos (HU-36, parte API)

**Historia**: HU-36 · **Sprint**: 10 · **Rama**: `sprint/10` · **Componente**: BE DB
**Entrada**: «Como cliente, quiero una lista de deseos. Criterio: agregar y quitar playeras; solo con sesión.»

## Historias de usuario

1. Con sesión, agrego y quito playeras publicadas; repetir la operación no duplica ni falla.
2. Con sesión, veo mi lista paginada con slug, nombre, imagen y precio desde, tal como los publica el catálogo.

## Requisitos

- **RF-001**: `GET /deseos`, `PUT /deseos/{disenoSlug}` y `DELETE /deseos/{disenoSlug}` exigen sesión (401).
- **RF-002**: La usuaria sale del token; ninguna ruta permite ver ni cambiar la lista de otra.
- **RF-003**: `PUT` es idempotente (204). Diseño inexistente, no publicado o sin variantes activas: 404 con el mismo mensaje.
- **RF-004**: `DELETE` es idempotente y responde siempre 204, exista o no el diseño: permite quitar uno retirado y no revela qué existe. El 404 uniforme aplica al alta.
- **RF-005**: `GET` pagina (`pagina` ≥ 1, `tamano` 1 a 50, por omisión 12; fuera de rango 400), del más reciente al más antiguo.
- **RF-006**: Un diseño despublicado no aparece ni cuenta en `total`. El registro se conserva: despublicar puede ser temporal y al republicar la usuaria recupera su lista.
- **RF-007**: Máximo 100 diseños visibles por usuaria; el alta 101 responde 409 (`conflicto`). Cien cubre de sobra un catálogo pequeño, cabe en dos páginas de 50 y acota el abuso. Los ocultos no ocupan lugar porque la usuaria no los ve para quitarlos; por eso, al republicar, la lista visible puede pasar de 100 sin perder nada. No es configurable.
- **RF-008**: Carrito, pedidos y pago no cambian.

## Criterios de éxito

- **CE-001**: Altas simultáneas no duplican ni rebasan el máximo (SQL Server real).
- **CE-002**: La migración se aplica sobre una base con datos sin modificar tablas existentes.
