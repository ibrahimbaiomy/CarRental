namespace CarRental.Web.Components.Shared;

public enum PopupKind
{
    /// <summary>Centered dialog (details, confirmations).</summary>
    Modal,

    /// <summary>Panel sliding from the inline end (edit forms). Full screen on phones.</summary>
    SidePanel,
}

public enum PopupSize
{
    Small,
    Medium,
    Large,
}
