# Especificación 901: Facturación CFDI (DIFERIDA · FUERA DE ALCANCE)

**Estado**: diferida, fuera de alcance. No se implementa durante el proyecto integrador. **La tienda no emite CFDI ni ningún comprobante fiscal.**

## Motivo
Requiere RFC, certificado de sello digital y un proveedor de timbrado. No aplica a un proyecto académico con pagos de prueba.

## Situación actual
- No se capturan ni guardan datos fiscales (RFC, régimen, uso del CFDI).
- El pedido guarda subtotal, envío y total en MXN; **no desglosa ni calcula IVA** y la fórmula de precio no tiene un término de impuestos.
- No hay puerto ni adaptador de facturación, endpoints, tablas ni proveedor elegido.

## Por qué se difiere
Sin emisor con RFC y sellos no se puede timbrar; el proveedor puede tener costo; y el tratamiento del IVA y de los envíos requiere asesoría contable.

## Cuando se retome
- Definir con asesoría el tratamiento del IVA y revisar la fórmula de precio (constitución, principio V).
- Elegir proveedor de timbrado (verificar costo y licencia).
- Puerto `IProveedorFacturacion` en Aplicación, adaptador en Infraestructura.
- Captura de datos fiscales y solicitud de factura por pedido, según `docs/fiscal/plantilla-datos-facturacion.md`.
- Cancelaciones y reembolsos de pedidos facturados.
- Actualizar el aviso de privacidad (spec 900) con los datos fiscales.

Cualquier texto en `docs/fiscal/` es un documento de ejemplo, no vigente.
