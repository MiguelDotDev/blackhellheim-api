# Investigación 031

| Tema | Decisión | Motivo / alternativas |
|---|---|---|
| Formato | 4–20, `A–Z0–9`, patrón `^[A-Za-z0-9]{4,20}\z` sobre el texto recortado, antes de pasar a mayúsculas | Fácil de dictar y teclear. Validar antes de convertir evita que un carácter no ASCII se vuelva ASCII. `\z` y no `$`, que admite un salto de línea final. |
| Normalización | `Trim` + `ToUpperInvariant`; los espacios interiores no se eliminan | Quitar espacios interiores adivina la intención. |
| Unicidad | El código normalizado es la clave primaria | No se edita ni se borra: una clave natural basta, sin `Id` extra ni unión para leer el pedido. |
| Inactivo | Columna `Activo`; sin endpoint | La spec web solo exige editar o desactivar «si el contrato lo permite». Desactivar es `[MANUAL]` por SQL. |
| Código no disponible | Rechazar con `400`, no ignorar | Ignorar crearía el pedido sin atribución y la clienta creería que se aplicó; el código no se puede añadir después. Con el rechazo no se crea ni se cobra nada y puede quitarlo. |
| Enumeración | Mismo error para inexistente e inactivo; sesión y límite en la validación | La existencia se revela por definición al validar. |
| Oráculo en `POST /pedidos` | El código se busca **después** de recotizar precios y envío, justo antes de insertar | Así no se puede sondear mandando un pedido inválido a propósito: para saber algo hace falta un pedido completo, que si el código sirve se crea de verdad. Coste: un código erróneo gasta una cotización. No se limita `POST /pedidos` para no frenar compras. |
| Límite de solicitudes | `AddRateLimiter` de ASP.NET Core, ventana fija, partición por `sub`, solo en la validación | Incluido en el framework. Es por instancia: con N réplicas el límite efectivo es N veces mayor. |
| Huella | La línea `creadora=<CODIGO>` se añade al final solo si hay código | Sin código el texto no cambia y los pedidos existentes conservan su huella. Alternativa: añadir siempre una línea vacía, descartada: rompería los reintentos en vuelo (`409`). |
| Orden | Formato (validador) → catálogo → huella y clave → cotización → disponibilidad → inserción | Una repetición no vuelve a validar el código (RF-009). |
| Carrera | Un código desactivado entre la comprobación y la inserción se acepta | Ventana mínima, sin efecto en dinero. |
| Exponer en `PedidoDto` | Sí, a la dueña | Es un dato que ella escribió; confirma qué se guardó (también en una repetición) y permite verlo al pagar un pendiente. Cambio aditivo. No va en `PedidoResumenDto`. |
| Validación previa | `POST /codigos-creadora/validar` | El backlog y la web (FR-001) exigen validar al aplicar, antes de que exista el pedido. |
| Duplicado en alta | `409` `codigo_creadora_duplicado` con `errores.codigo` | La web muestra el error junto al campo. |
| Dependencias | Ninguna nueva | Principio IV. |

## Decisiones aprobadas (2026-12-03)
| # | Pregunta | Propuesta | Alternativa y efecto |
|---|---|---|---|
| A1 | ¿Desactivar códigos desde el panel? | No; SQL `[MANUAL]` | `PATCH /admin/codigos-creadora/{codigo}`: una tarea más aquí y otra en la web. |
| A2 | ¿Aceptar guiones o guion bajo? | No | Ampliar el patrón antes de crear el primer código. |
| A3 | ¿Endpoint de validación (no figuraba en el encargo)? | Sí | Sin él no se cumple «se valida al aplicarlo» ni FR-001 de la web. |
| A4 | ¿Límite 10/min y `429`? | Sí | Sin límite, la validación permite probar códigos sin freno. |
| A5 | ¿Mostrar `codigoCreadora` en el pedido? | Sí | Omitirlo; la web no lo exige hoy. |
| A6 | ¿Rechazar un código no disponible al crear el pedido? | Sí | Ignorarlo: nunca frena la compra, pero pierde atribuciones sin avisar. |
