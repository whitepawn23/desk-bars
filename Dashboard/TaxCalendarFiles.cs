using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace DesktopBars;

internal sealed class TaxCalendarFiles(string directory)
{
    internal const int MaxCsvBytes = 250_000;
    private const int MaxInventoryBytes = 500_000;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly object saveGate = new();

    internal sealed record Entry(string Name, string? Csv = null, string? Error = null);

    internal IReadOnlyList<Entry> Read() => ReadInventory().Entries;

    internal (string Name, IReadOnlyList<Entry> Entries) Save(string sourceName, string csv)
    {
        if (csv.Length == 0 || Utf8.GetByteCount(csv) > MaxCsvBytes)
            throw new IOException("El CSV debe contener datos y ocupar como máximo 250 KB.");
        var bytes = Utf8.GetBytes(csv);
        var stem = SafeStem(sourceName);
        lock (saveGate)
        {
            EnsureLocalDirectory();
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            var ownsTemporary = false;
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemporary = true;
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }
                if (bytes.Length > ReadInventory().RemainingBytes)
                    throw new IOException("La carpeta de calendarios admite hasta 500 KB de CSV cargados.");

                var name = Publish(temporary, stem);
                ownsTemporary = false;
                var entries = Read();
                if (!entries.Any(entry => entry.Name == name && entry.Csv == csv))
                    throw new IOException($"Se guardó «{name}», pero no está disponible en el inventario. Vuelve a leer la carpeta.");
                return (name, entries);
            }
            finally
            {
                if (ownsTemporary) File.Delete(temporary);
            }
        }
    }

    internal static async Task<string> ReadDroppedCsvAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        var bytes = new byte[CheckedLength(stream)];
        await stream.ReadExactlyAsync(bytes);
        return Decode(bytes);
    }

    private (IReadOnlyList<Entry> Entries, int RemainingBytes) ReadInventory()
    {
        EnsureLocalDirectory();
        var entries = new List<Entry>();
        var remaining = MaxInventoryBytes;
        var full = false;
        if (!Directory.Exists(directory)) return (entries, remaining);

        foreach (var path in Directory.EnumerateFiles(directory, "*.csv").Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(path);
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Los enlaces a otros archivos no se cargan.");
                using var stream = File.OpenRead(path);
                var length = CheckedLength(stream);
                if (length > remaining)
                {
                    full = true;
                    throw new IOException("El archivo supera el límite total de 500 KB de la carpeta.");
                }
                var bytes = new byte[length];
                stream.ReadExactly(bytes);
                entries.Add(new(name, Decode(bytes)));
                remaining -= length;
            }
            catch (DecoderFallbackException)
            {
                entries.Add(new(name, Error: "El archivo debe estar codificado en UTF-8."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                entries.Add(new(name, Error: ex is UnauthorizedAccessException ? "No se pudo leer el archivo." : ex.Message));
            }
        }
        return (entries, full ? 0 : remaining);
    }

    private void EnsureLocalDirectory()
    {
        for (DirectoryInfo? folder = new(directory); folder != null; folder = folder.Parent)
        {
            if (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("La carpeta de calendarios no puede estar redirigida mediante un enlace.");
        }
    }

    private string Publish(string temporary, string stem)
    {
        for (var number = 1; ; number++)
        {
            var name = number == 1 ? stem + ".csv" : $"{stem}-{number}.csv";
            var destination = Path.Combine(directory, name);
            try
            {
                File.Move(temporary, destination, overwrite: false);
                return name;
            }
            catch (IOException) when (Path.Exists(destination)) { }
        }
    }

    private static int CheckedLength(FileStream stream)
    {
        var length = stream.Length;
        if (length > MaxCsvBytes) throw new IOException("El CSV supera el límite de 250 KB.");
        return (int)length;
    }

    private static string Decode(ReadOnlySpan<byte> bytes) =>
        Utf8.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes);

    private static string SafeStem(string sourceName)
    {
        var name = Path.GetFileNameWithoutExtension(Path.GetFileName(sourceName));
        var invalid = Path.GetInvalidFileNameChars();
        var stem = new string(name.Select(c => invalid.Contains(c) ? '_' : c).Take(100).ToArray()).Trim(' ', '.');
        if (stem.Length > 0 && char.IsHighSurrogate(stem[^1])) stem = stem[..^1].TrimEnd(' ', '.');
        if (stem.Length == 0) return "calendario";
        return Regex.IsMatch(stem, @"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³]) *(?:\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ? "_" + stem : stem;
    }
}
