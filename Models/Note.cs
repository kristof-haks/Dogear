namespace Dogear.Models;

/// <summary>A single sticky note. Bounds are physical pixels on the virtual desktop; 0 width means "not placed yet".</summary>
public sealed class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Rtf { get; set; } = "";
    public string PlainText { get; set; } = "";
    public string Color { get; set; } = Services.Palette.Default;
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsOpen { get; set; }
    public bool IsPinned { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime Modified { get; set; } = DateTime.UtcNow;

    /// <summary>When the note was moved to the trash (null: not in the trash). Changed only by NoteStore (Trash, Restore, and notes synced from another PC).</summary>
    public DateTime? DeletedAt { get; set; }

    /// <summary>Last change to anything synced (text, colour, trash state); the newer copy wins when syncing.</summary>
    public DateTime Stamp { get; set; } = DateTime.UtcNow;

    public bool HasBounds => Width > 0 && Height > 0;

    public Note Clone() => (Note)MemberwiseClone();

    public void CopyFrom(Note o)
    {
        (Rtf, PlainText, Color) = (o.Rtf, o.PlainText, o.Color);
        (X, Y, Width, Height) = (o.X, o.Y, o.Width, o.Height);
        (IsOpen, IsPinned, Created, Modified) = (o.IsOpen, o.IsPinned, o.Created, o.Modified);
        (DeletedAt, Stamp) = (o.DeletedAt, o.Stamp);
    }

    /// <summary>True when the note has no text (empty checklist boxes don't count) and no embedded pictures.</summary>
    public bool IsEmpty => PlainText.Split((char)13, (char)10).All(l => Services.RichText.WithoutBox(l.Trim()).Trim().Length == 0)
        && !Rtf.Contains("\\pict", StringComparison.Ordinal);
}
