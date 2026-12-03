# Validación 029
Prerrequisitos: `dotnet`, Docker (SQL Server de pruebas), HU-22 y HU-28 (ya integradas).
1. `dotnet test --filter "FullyQualifiedName~Pago|FullyQualifiedName~Stripe|FullyQualifiedName~Webhooks"`: verificador, casos de uso, consumidores, endpoint y SQL Server con dobles (sin red).
2. `dotnet test --filter "FullyQualifiedName~Contrato"`: el documento publicado coincide con [contratos/openapi.yaml](contratos/openapi.yaml).
3. `[MANUAL]` con claves de prueba y `stripe listen --forward-to localhost:5068/webhooks/stripe` (usa el secreto que imprime `stripe listen`): la tarjeta de prueba marca el pedido `Pagado`; la ficha de OXXO lo deja `PendientePago` y otro «Pagar» responde 409. Revisar ahí los puntos sin verificar de [research.md](research.md).
4. `[MANUAL]` en la misma prueba con claves de prueba: al pagar y al cancelar, el navegador vuelve a `Stripe__UrlExito` o `Stripe__UrlCancelacion` con `pedido=<id del pedido>` y los parámetros que ya tuviera la base. El parámetro solo identifica el pedido en la web; el estado de pago se consulta a la API.
