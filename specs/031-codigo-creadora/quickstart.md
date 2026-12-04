# Validación 031

Prerrequisitos: `dotnet`, Docker (SQL Server de pruebas).

1. `dotnet test --filter "FullyQualifiedName~Creadora|FullyQualifiedName~Pedido|FullyQualifiedName~Contrato|FullyQualifiedName~Persistencia"` y después `dotnet test` completo.
2. `docker compose up -d`; con sesión de administradora: `POST /admin/codigos-creadora` `{"codigo":" ana10 ","nombreCreadora":"Ana"}` → `201` con `ANA10`; repetir → `409`.
3. Con sesión de clienta: `POST /admin/codigos-creadora` → `403`; `POST /codigos-creadora/validar` `{"codigo":"ana10"}` → `200`; `{"codigo":"NOEXISTE"}` → `400`; la solicitud 11 del minuto → `429`.
4. `POST /pedidos` con `Idempotency-Key: k1` y `codigoCreadora: "ana10"` → `201` con `ANA10`; repetir → `200`; sin el código → `409`.
5. `[MANUAL]` Desactivar el código por SQL ([modelo-datos.md](modelo-datos.md)): validar → `400`; repetir el paso 4 → `200`.
6. `[MANUAL]` Tras desplegar la API: crear un código, comprar con él en modo de pruebas de Stripe y comprobar que el cobro es el `totalMxn` de siempre.
