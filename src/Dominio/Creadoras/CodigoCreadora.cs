using System.Text.RegularExpressions;
using BlackHellHeim.Dominio.Disenos;

namespace BlackHellHeim.Dominio.Creadoras;

/// <summary>Código de creadora (constitución IX): solo atribuye pedidos; no da descuento ni comisión.</summary>
public sealed partial class CodigoCreadora
{
    public const int MaxCodigo = 20;
    public const int MaxNombre = 120;

    private CodigoCreadora() { }

    public string Codigo { get; private set; } = "";
    public string NombreCreadora { get; private set; } = "";
    public bool Activo { get; private set; }
    public DateTimeOffset CreadoUtc { get; private set; }

    /// <summary>Extremos recortados y mayúsculas; null si no son de 4 a 20 letras A–Z o dígitos.</summary>
    public static string? Normalizar(string? texto)
    {
        var recortado = texto?.Trim() ?? "";
        // El formato se valida antes de pasar a mayúsculas: ningún carácter no ASCII puede volverse ASCII.
        return Formato().IsMatch(recortado) ? recortado.ToUpperInvariant() : null;
    }

    public static CodigoCreadora Crear(string codigo, string nombreCreadora, DateTimeOffset ahora)
    {
        var normalizado = Normalizar(codigo) ?? throw new ReglaDeNegocioException("codigo_invalido", "El código tiene de 4 a 20 letras o números.");
        var nombre = nombreCreadora.Trim();
        if (nombre.Length is 0 or > MaxNombre) throw new ReglaDeNegocioException("nombre_invalido", "El nombre de la creadora tiene de 1 a 120 caracteres.");
        return new CodigoCreadora { Codigo = normalizado, NombreCreadora = nombre, Activo = true, CreadoUtc = ahora };
    }

    [GeneratedRegex(@"^[A-Za-z0-9]{4,20}\z")]
    private static partial Regex Formato();
}
