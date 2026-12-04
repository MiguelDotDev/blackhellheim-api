# Cambios al contrato 028 (se aplican en la tarea T008, junto con el código)

## `CrearPedidoSolicitud` (`POST /pedidos`): propiedad nueva, opcional
```yaml
        codigoCreadora:
          type: [string, 'null']
          description: Opcional; 4 a 20 letras o dígitos, sin distinguir mayúsculas. Ausente, null o vacío es "sin código". No cambia los montos. Forma parte de la huella de idempotencia.
```

## `PedidoDto` (`POST /pedidos` 200 y 201, `GET /pedidos/{id}` 200): propiedad nueva
Se añade `codigoCreadora` a `required` y:
```yaml
        codigoCreadora:
          type: [string, 'null']
          description: Código guardado en el pedido, normalizado; null si no lleva.
```

## `POST /pedidos`: sin estados nuevos
| Estado | Caso añadido | Cuerpo |
|---|---|---|
| `400` | formato inválido | `errores.codigoCreadora`: «El código tiene de 4 a 20 letras o números.» |
| `400` | inexistente o inactivo | `errores.codigoCreadora`: «Ese código no está disponible.» |
| `409` | misma clave con otro código, o al añadirlo o quitarlo | como hoy |

`GET /pedidos/{id}` no cambia de estados. `GET /pedidos` (HU-34) no cambia.
