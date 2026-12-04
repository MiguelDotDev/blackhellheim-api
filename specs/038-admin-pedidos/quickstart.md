# Validación 038

Prerrequisitos: `dotnet` y Docker (SQL Server de pruebas).

1. `dotnet test --filter "FullyQualifiedName~Pedido|FullyQualifiedName~Contrato"` y después `dotnet test` completo.
2. `docker compose up -d`; sin token: `GET /admin/pedidos` → `401`. Con sesión de clienta: las 4 rutas → `403`.
3. Con sesión de administradora: `GET /admin/pedidos?tamano=10` → pedidos de todas, sin domicilio; `?estado=Pagado` filtra; `?estado=Otro` y `?tamano=51` → `400`.
4. `GET /admin/pedidos/{id}` → detalle con domicilio y `Cache-Control: no-store`; id inexistente → `404`.
5. `POST /admin/pedidos/{id}/entregar` sobre un pedido `Pagado` → `409` `transicion_invalida`.
6. `GET /admin/ventas` sin entregados → ceros; `compras` de un código = `total` de `?codigo=X&soloCompras=true`.

La entrega exitosa **no se puede validar a mano** (nada llega a `Enviado`; no se cambia el estado por SQL). La cubren las pruebas automáticas.
