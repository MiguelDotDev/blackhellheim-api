using System.Globalization;

namespace BlackHellHeim.Aplicacion.Comun.Registro;

/// <summary>Prepara un valor externo antes de registrarlo (evita falsificar líneas del log).</summary>
public static class TextoRegistro
{
    /// <summary>Recorta a <paramref name="maximo"/> y cambia por un espacio los controles, formatos y separadores de línea.</summary>
    public static string Limpiar(string? texto, int maximo) =>
        string.Create(Math.Min(texto?.Length ?? 0, maximo), texto, static (destino, origen) =>
        {
            for (var i = 0; i < destino.Length; i++)
            {
                destino[i] = char.GetUnicodeCategory(origen![i]) is UnicodeCategory.Control or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? ' ' : origen[i];
            }
        });
}
