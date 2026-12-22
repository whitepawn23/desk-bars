using System.IO;
using System.Text;
using System.Text.Json;

namespace DesktopBars;

/// <summary>Receives an agenda in bounded messages and publishes only a complete snapshot.</summary>
internal sealed class TaxScheduleTransfer(string path)
{
    internal const int MaxLength = 32 * 1024 * 1024;
    private const int MaxPartLength = 128 * 1024;
    private string? requestId;
    private int expectedLength;
    private StringBuilder? buffer;

    /// <summary>Begins one transfer per window, with lengths measured in UTF-16 code units on both sides of the bridge.</summary>
    internal void Start(string id, int length)
    {
        Reset();
        if (length is < 2 or > MaxLength)
            throw new IOException("La agenda supera el tamaño admitido de 32 millones de caracteres.");
        requestId = id;
        expectedLength = length;
        buffer = new StringBuilder();
    }

    internal void Append(string id, int offset, string part)
    {
        var draft = Require(id);
        if (offset != draft.Length || part.Length is < 1 or > MaxPartLength ||
            part.Length > expectedLength - draft.Length)
            throw new IOException("La agenda llegó incompleta o fuera de orden. Vuelve a guardar.");
        draft.Append(part);
    }

    /// <summary>Validates the assembled JSON before replacing the on-disk snapshot. Incomplete transfers never reach disk.</summary>
    internal bool Complete(string id)
    {
        var draft = Require(id);
        if (draft.Length != expectedLength)
            throw new IOException("La agenda llegó incompleta. Vuelve a guardar.");
        var json = draft.ToString();
        Reset();
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new IOException("La agenda recibida no es válida.");
        if (File.Exists(path) && File.ReadAllText(path) == json) return false;

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return true;
    }

    internal void Reset()
    {
        requestId = null;
        buffer = null;
        expectedLength = 0;
    }

    private StringBuilder Require(string id) => buffer is { } draft && id == requestId ? draft
        : throw new IOException("No hay una transferencia de agenda activa. Vuelve a guardar.");
}
