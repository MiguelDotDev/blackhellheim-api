# Plan 036: Lista de deseos (parte API)

- **D1** Capas como el carrito: `Dominio/Deseos`, `Aplicacion/Deseos`, `Infraestructura/Deseos`, `Api/Endpoints/DeseosEndpoints.cs`.
- **D2** «Disponible» es la misma regla del catálogo (publicado con alguna variante activa).
- **D3** El máximo se garantiza con una sola sentencia `INSERT … SELECT` con `UPDLOCK, HOLDLOCK`; la clave primaria impide duplicados.
- **D4** El precio desde lo calcula `ICalculadoraPrecios`; sin tipo de cambio es `null`, como en el catálogo (no hay 503).
- **D5** Migración `AgregarListaDeseos`: solo crea tabla e índices. Sin dependencias nuevas.

## Riesgos

- La spec web 036 dice que una playera retirada «se marca no disponible»; este contrato la oculta. La web debe ajustar ese caso.
