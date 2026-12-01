# Investigación 024 (Fase 0)

| Tema | Decisión | Motivo / alternativas |
|---|---|---|
| Identificar la línea | Pareja (`DisenoId`, `VarianteId`). La web envía `disenoSlug` + `varianteId` (ya expuestos por el catálogo; `varianteId` desde el commit 5647013) y el servidor resuelve `DisenoId` | Las variantes se comparten entre diseños (`DisenosVariantes`): solo con la variante no se sabe qué arte imprimir. Alternativa: exponer `disenoId` en el catálogo, descartada para no cambiar otra vez el contrato de la 019. |
| Fusión | Suma con tope 10, líneas inválidas omitidas e informadas, no idempotente | Es lo que pide el criterio («se fusiona»); la web vacía su copia local. Alternativa «gana el servidor» pierde lo que la clienta eligió como visitante. |
| Precios | `ICalculadoraPrecios.PrepararAsync` una vez por solicitud; sin tipo de cambio → 503 | Principio V y comportamiento de HU-19/20. |
| Concurrencia | Última escritura gana por línea; índice único (CarritoId, DisenoId, VarianteId) y upsert condicionado | Dos pestañas no deben duplicar líneas. |
| Límites | 20 líneas, 10 unidades, en `Carrito__MaxLineas` y `Carrito__MaxCantidad` validados al arrancar | Supuestos de la spec, ajustables. |
| Dependencias | Ninguna nueva | Principio IV. |
