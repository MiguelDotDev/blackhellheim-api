# Modelo de datos 026
Sin tablas ni migración: la cotización no se persiste (HU-28 guardará el método y el costo elegidos en el pedido). Valores: `DomicilioEnvio` (ciudad, código postal de 5 dígitos sin validar su existencia, estado opcional que se conserva para HU-30), `LineaCotizar` (disenoSlug, varianteId, cantidad 1 a 10, hasta 20) y `MetodoEnvioDto`.
