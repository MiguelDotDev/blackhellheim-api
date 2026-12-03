# Especificación 034: Historial de pedidos con detalle (parte API)

**Historia**: HU-34 (Sprint 9) · **Repos**: api + web (aquí solo la API) · **Creada**: 2026-12-03

**Entrada**: «Como cliente, quiero mi historial de pedidos con detalle. Criterio: lista mis pedidos paginados y abre el detalle de cada uno.»

**Depende de**: HU-13 (sesión), HU-28 (pedidos), HU-29 (pago). La consume la parte web de HU-34 y la página de detalle de HU-33 (web).

## Escenarios de uso
1. **Dado** una clienta con pedidos, **cuando** pide `GET /pedidos`, **entonces** recibe solo los suyos, del más reciente al más antiguo, paginados y con el total.
2. **Dado** una clienta sin pedidos o una página más allá de la última, **entonces** recibe `elementos` vacío (con el `total` real).
3. **Dado** un pedido propio, **cuando** pide `GET /pedidos/{id}`, **entonces** ve estado, líneas (nombre del diseño, color, talla, cantidad, precio), subtotal, método y costo de envío, total, domicilio y fecha de pago si existe.
4. Un pedido ajeno responde `404`, igual que uno inexistente. Sin sesión, `401`.

## Requisitos
- **RF-001** `GET /pedidos` exige sesión y filtra por la usuaria del token.
- **RF-002** Orden por fecha de creación descendente.
- **RF-003** `pagina` desde 1 (por omisión 1); `tamano` de 1 a 50 (por omisión 10); fuera de rango → `400`.
- **RF-004** Cada elemento: `id`, `creadoUtc`, `estado`, `totalMxn`, `lineas`, `piezas`.
- **RF-007** `estado` se declara en el OpenAPI como enum con los estados del dominio.
- **RF-005** El detalle agrega `disenoNombre`, `color` y `talla` por línea y `pagadoUtc`.
- **RF-006** No se publican ids de Printful, alertas, intentos de pago, clave de idempotencia, huella ni id de usuaria.

## Criterios de éxito
- **CE-001** Ninguna clienta ve en la lista ni en el detalle un pedido de otra.
- **CE-002** Recorrer las páginas devuelve cada pedido una vez, si no se crean pedidos entre consultas.

## Supuestos y fuera de alcance
Nombre, color y talla se leen del catálogo vigente (la línea solo congela ids y precio). Fuera: filtro por estado, número y enlace de guía (HU-32), detalle del intento de pago y las pantallas web.
