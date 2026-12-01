# Tareas 024: Carrito de compras (parte API)

Etiquetas: [BE] [DB] [MANUAL]. Pruebas primero (constitución III). Formato: `- [ ] Tnnn [P] [USn] [etiqueta] descripción con ruta`.

## Fase 1: Preparación
- [x] T001 [BE] Prueba de contrato de `contratos/openapi.yaml` en `src/Pruebas/Api` (falla hasta tener los endpoints); al final quitar `x-pendiente`.
- [x] T002 [BE] Agregar `varianteId` (Guid) a `VarianteCatalogoDto`, a su consulta y al contrato de la 019, con pruebas. Hecha en el commit 5647013 (`HU-19: varianteId e imagenesPorColor en el detalle del catálogo`): cubre DTO, consulta, contrato y pruebas; no queda nada pendiente.
- [ ] T003 [MANUAL] Coordinar con `blackhellheim-web` el carrito local de visitante y la llamada `POST /carrito/fusionar` tras iniciar sesión.

## Fase 2: Base común
- [x] T004 [DB] Dominio `src/Dominio/Carritos`: `Carrito` (Id, UsuarioId, ActualizadoUtc) y `LineaCarrito` (Id, CarritoId, DisenoId, VarianteId, Cantidad tinyint) con reglas: la pareja diseño+variante es la identidad de la línea; cantidad entre 1 y 10, máximo 20 líneas distintas, fusión que suma con tope 10.
- [x] T005 [DB] Configuración EF y migración `AgregarCarrito`: `Carritos` FK a usuarios en cascada y único (UsuarioId); `LineasCarrito` FK a Carritos en cascada, a Disenos y a Variantes, FK compuesta (DisenoId, VarianteId) a `DisenosVariantes`, único (CarritoId, DisenoId, VarianteId) y restricción CHECK de `Cantidad` entre 1 y 10; actualizar la prueba que cuenta migraciones.
- [x] T006 [BE] Opciones `Carrito__MaxLineas`=20 y `Carrito__MaxCantidad`=10 validadas al arrancar, puerto `IRepositorioCarritos` en `src/Aplicacion/Carritos` y registro en `src/Api/Comun/RegistroCarritos.cs`.

## Fase 3: US1 ver y editar el carrito (P1)
Criterio independiente: con sesión se crea, actualiza, elimina y consulta una línea con precios del servidor.
- [x] T007 [P] [BE] [US1] Pruebas de dominio y de `FijarLineaCarrito`/`ObtenerCarrito`/`VaciarCarrito`: éxito, cantidad 0 elimina, cantidad 11 o -1 → 400, diseño inexistente o no publicado → 400, variante inexistente o inactiva → 400, variante que no pertenece al diseño → 400, mismo `varianteId` en dos diseños = dos líneas, línea 21 → 400, variante desactivada después → `disponible: false` sin sumar al total, carrito vacío, sin sesión → 401.
- [x] T008 [BE] [US1] Casos de uso y repositorio (`src/Aplicacion/Carritos`, `src/Infraestructura/Carritos`); el DTO se arma con `ICalculadoraPrecios.PrepararAsync` y los datos de variante y diseño.
- [x] T009 [BE] [US1] `src/Api/Endpoints/CarritoEndpoints.cs`: `GET /carrito`, `PUT /carrito/lineas/{disenoSlug}/{varianteId}`, `DELETE /carrito` (solo con sesión, DTO y ProblemDetails).

## Fase 4: US2 fusionar (P1)
Criterio independiente: fusionar un carrito de visitante con líneas válidas e inválidas conserva las válidas e informa las omitidas.
- [x] T010 [P] [BE] [US2] Pruebas de `FusionarCarrito`: suma con tope 10, líneas nuevas (diseño+variante), línea inválida o pareja inexistente omitida e informada (`omitidas` con motivo), más de 20 líneas → 400, carrito vacío, fusionar dos veces suma.
- [x] T011 [BE] [US2] `FusionarCarrito` y `POST /carrito/fusionar`.

## Fase 5: US3 el servidor decide el precio (P1)
- [x] T012 [P] [BE] [US3] Pruebas: un campo `precio` en el cuerpo se ignora; sin tipo de cambio → 503 con ProblemDetails y sin precios inventados; CE-001 y CE-003.
- [x] T013 [BE] [US3] Mapeo del 503 sin tipo de cambio y ajustes que dejen las pruebas en verde.

## Fase 6: Cierre
- [x] T014 [P] [BE] SQL Server real: único por usuaria y por línea (carrito, diseño, variante), FK compuesta a `DisenosVariantes`, CHECK de cantidad, cascada, CE-002 (20 líneas bajo 500 ms) en `src/Pruebas/Carritos`.
- [x] T015 [BE] Quitar `x-pendiente` del contrato, `dotnet build`/`dotnet test` en verde, tareas marcadas, fila de `docs/scrum/backlog.md` = Hecha y commit `HU-24: carrito`.

## Dependencias y paralelismo
Fase 2 bloquea las historias; T002 ya está hecha (5647013). US2 y US3 usan el DTO de US1 (T008). MVP = fases 1–3.

**Trazabilidad**: RF-001→T007–T011; RF-002→T004–T006,T014; RF-003→T012–T013; RF-004→T010–T011; RF-005→T007; RF-006→todas; RF-007→T002 (hecha); CE-001→T012; CE-002→T014; CE-003→T010.
