# Validación 034
Prerrequisitos: `dotnet` y Docker (SQL Server de pruebas).
1. `dotnet test --filter "FullyQualifiedName~Pedido"`.
2. `dotnet test --filter "FullyQualifiedName~Contrato"`: `/openapi/v1.json` coincide con los contratos.
3. Con sesión: `GET /pedidos?pagina=1&tamano=10` → pedidos propios; `GET /pedidos/{id}` → detalle; con otra cuenta ese id → `404`; sin token → `401`; `tamano=51` → `400`.
