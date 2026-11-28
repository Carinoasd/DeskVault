namespace DeskVault.Core.Models;

public sealed class StickyNote
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public double X { get; set; } = 420;
    public double Y { get; set; } = 40;
    public double Width { get; set; } = 320;
    public double Height { get; set; } = 380;
    public bool IsCollapsed { get; set; }
    public bool AutoCollapse { get; set; }
    public bool IsLocked { get; set; }
    public bool IsVisible { get; set; } = true;
    public string BodyText { get; set; } = "";
    public NoteSection ActiveSection { get; set; } = NoteSection.Memo;
    public int SortOrder { get; set; }
    /// <summary>Colour of the strip along the note's top edge.</summary>
    public NoteColor Color { get; set; }

    public PixelRect Bounds
    {
        get => new(X, Y, Width, Height);
        set { X = value.X; Y = value.Y; Width = value.Width; Height = value.Height; }
    }
}

public sealed class ChecklistItem
{
    public long Id { get; set; }
    public long NoteId { get; set; }
    public string Text { get; set; } = "";
    public bool IsDone { get; set; }
    public int SortOrder { get; set; }
    public DateTime? DoneAt { get; set; }
}

public sealed class CountdownItem
{
    public long Id { get; set; }
    public long NoteId { get; set; }
    public string Title { get; set; } = "";
    public string? Memo { get; set; }
    public DateTime TargetDate { get; set; } = DateTime.Today.AddDays(30);
    public Recurrence Recurrence { get; set; } = Recurrence.Once;
    /// <summary>Preferred day-of-month for monthly/yearly recurrence (keeps the 31st across short months).</summary>
    public int AnchorDay { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Today;
    public DateTime? LastCompletedAt { get; set; }
    public bool IsCompleted { get; set; }
    public int SortOrder { get; set; }
    /// <summary>Days before the date when it turns orange (0: the default, 7).</summary>
    public int WarnDays { get; set; }
    /// <summary>Days before the date when it turns red (0: the default, 3).</summary>
    public int AlertDays { get; set; }
}
