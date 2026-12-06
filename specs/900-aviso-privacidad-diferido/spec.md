# Especificación 900: Aviso de privacidad (DIFERIDA · FUERA DE ALCANCE)

**Estado**: diferida, fuera de alcance. No se implementa durante el proyecto integrador. **Hoy la tienda no tiene aviso de privacidad vigente y este documento no acredita cumplimiento legal alguno.**

## Motivo
Obligación legal (protección de datos personales en México; confirmar con asesoría la ley y los requisitos vigentes) que debe atenderse antes de operar comercialmente. El proyecto es académico y los pagos se han probado en modo de pruebas de Stripe.

**Riesgo abierto**: la API está desplegada y el registro es público; nada impide que alguien capture datos reales. Mientras no se atienda esta spec, usar solo datos ficticios.

## Datos personales que guarda la API hoy

| Dato | Dónde | Para qué | Quién lo ve |
|---|---|---|---|
| Correo (también es el nombre de usuario), hash de la contraseña, fecha de alta, rol, contador de intentos y bloqueo | Tablas de Identity (`AspNetUsers` y relacionadas) | Cuenta e inicio de sesión | La propia usuaria (correo y rol) |
| Hash de tokens de refresco y sus fechas | `TokensRefresco` | Mantener y revocar sesiones | Nadie por la API |
| Domicilio de envío: destinataria, teléfono, calle, ciudad, estado, código postal | `Pedidos` | Entregar el pedido | La usuaria y la administradora |
| Pedidos: productos, importes, estado, fechas, código de creadora | `Pedidos`, `LineasPedido`, `BorradoresPedido` | Vender, producir y contar ventas por código | La usuaria y la administradora |
| Intentos de pago: identificadores de Stripe, método, importes, estado | `IntentosPago` | Cobrar y conciliar | Uso interno |
| Carrito y lista de deseos | `Carritos`, `LineasCarrito`, `ListaDeseos` | Conservar la selección | La usuaria |
| Reseñas: estrellas, comentario y alias opcionales | `Resenas` | Opinión sobre un diseño | Pública (alias o «Compradora verificada», sin correo); la administradora puede ocultarla |
| Cuerpo completo de los webhooks recibidos | `EventosWebhook` | Idempotencia y diagnóstico | Uso interno. Se guarda sin depurar: **puede contener datos personales** que envíen Stripe o Printful |

La cookie `refresh` (HttpOnly) mantiene la sesión. La columna `PhoneNumber` de Identity existe pero la API no la llena.

## A quién salen datos

| Destino | Qué envía la API |
|---|---|
| Printful (cotizar envío) | País, ciudad, código postal y productos |
| Printful (borrador de pedido) | Nombre, domicilio, estado, teléfono y productos |
| Stripe (sesión de pago) | Identificador del pedido e importe. Lo que la persona capture en la página de Stripe lo recibe Stripe; la API no guarda datos de tarjeta |
| Microsoft Azure | Aloja la API, la base y los registros (despliegue en `westus3`, fuera de México) |

No se revisó de forma exhaustiva qué datos acaban en los registros de la aplicación o de la plataforma.

## Lo que NO existe
- Aviso de privacidad publicado, ni registro de su aceptación.
- Endpoints o procedimiento para derechos ARCO, exportación o eliminación de cuenta (los pedidos impiden borrar la usuaria en la base).
- Plazos de conservación o purga programada. `EventosWebhook` no se purga; la purga de tokens caducados está implementada en el repositorio, pero la aplicación no la invoca.
- Cifrado a nivel de aplicación del domicilio o del teléfono.
- Revisión legal.

Sí se puede, por la API: quitar elementos de la lista de deseos, vaciar el carrito y borrar la reseña propia (si estaba oculta, se elimina el texto y queda la marca con las estrellas).

## Cuando se retome
- Redactar el aviso integral y el simplificado a partir de la plantilla `docs/legal/plantilla-aviso-privacidad.md`, con asesoría.
- Registrar la aceptación en el alta de cuenta (versión y fecha).
- Derechos ARCO y eliminación de cuenta, decidiendo qué se conserva de los pedidos.
- Plazos de conservación y depuración de `EventosWebhook`, tokens y registros.
- Revisar los términos y las transferencias con Stripe, Printful y Azure.

Cualquier texto en `docs/legal/` es un documento de ejemplo, no vigente.
