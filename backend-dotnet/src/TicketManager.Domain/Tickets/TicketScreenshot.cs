namespace TicketManager.Domain.Tickets;

public sealed class TicketScreenshot
{
    public const int MaxBytes = 2 * 1024 * 1024;

    private TicketScreenshot()
    {
        ContentType = string.Empty;
        Data = [];
    }

    private TicketScreenshot(string contentType, byte[] data)
    {
        ContentType = contentType;
        Data = data;
    }

    public int TicketId { get; private set; }

    public string ContentType { get; private set; }

    public byte[] Data { get; private set; }

    public void AttachTo(int ticketId)
    {
        TicketId = ticketId;
    }

    public void ReplaceWith(TicketScreenshot screenshot)
    {
        ContentType = screenshot.ContentType;
        Data = screenshot.Data;
    }

    // Le type est déduit du contenu réel du fichier, jamais de ce que déclare le client.
    public static TicketScreenshot Create(byte[] data)
    {
        if (data.Length == 0)
        {
            throw new ArgumentException("La capture d'écran est vide.", nameof(data));
        }

        if (data.Length > MaxBytes)
        {
            throw new ArgumentException("La capture d'écran ne doit pas dépasser 2 Mo.", nameof(data));
        }

        var contentType = DetectContentType(data)
            ?? throw new ArgumentException("La capture d'écran doit être une image PNG, JPEG, GIF ou WebP.", nameof(data));

        return new TicketScreenshot(contentType, data);
    }

    private static string? DetectContentType(byte[] data)
    {
        if (data.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "image/png";
        }

        if (data.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
        {
            return "image/jpeg";
        }

        if (data.AsSpan().StartsWith("GIF87a"u8) || data.AsSpan().StartsWith("GIF89a"u8))
        {
            return "image/gif";
        }

        if (data.Length > 12 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return null;
    }
}
