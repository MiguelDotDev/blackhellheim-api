# Plan 034: Historial de pedidos (parte API)

**Spec**: [spec.md](spec.md) · **Contrato**: [contratos/openapi.yaml](contratos/openapi.yaml) · **Validación**: [quickstart.md](quickstart.md)

## Decisiones
1. `ListarPedidosQuery` con su validador; `IRepositorioPedidos.ListarAsync` filtra por usuaria, ordena por (`CreadoUtc`, `Id`) descendente y pagina en la base.
2. Misma forma de paginación que el catálogo (HU-19): `pagina`, `tamano`, `total`.
3. El detalle amplía `PedidoDto` (cambio aditivo, también visible en `POST /pedidos`); su esquema vive en el contrato 028, actualizado.
4. Sin cambio de esquema ni migración: el índice (`UsuarioId`, `CreadoUtc`) ya existe. **Dependencias nuevas: ninguna.**

## Constitución
I, II, III, IV, V, VII, VIII y XI cumplen; VI, IX y X no aplican.

## Pruebas
HTTP con dobles (`HistorialPedidosPruebas`), SQL Server real (`PedidosSqlServerPruebas`) y contrato publicado (`ContratoPedidosPruebas` compone todos los contratos).

## Límite conocido
Un parámetro no numérico responde `400` sin cuerpo ProblemDetails (comportamiento del enlazador, igual en el catálogo).
