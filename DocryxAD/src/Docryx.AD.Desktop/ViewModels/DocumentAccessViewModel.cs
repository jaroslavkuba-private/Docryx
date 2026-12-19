using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.AD.Access;
using Docryx.AD.Desktop.Resources;

namespace Docryx.AD.Desktop.ViewModels;

/// <summary>An access level with its localized label.</summary>
public sealed record LevelChoice(AccessLevel Level, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>A principal kind (user or role) with its localized label.</summary>
public sealed record KindChoice(PrincipalKind Kind, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>Editable right on the document.</summary>
public sealed partial class AccessRow(PrincipalKind kind, string principal, LevelChoice level) : ObservableObject
{
    [ObservableProperty]
    private LevelChoice level = level;

    /// <summary>User or role.</summary>
    public PrincipalKind Kind { get; } = kind;

    /// <summary>User id or role code.</summary>
    public string Principal { get; } = principal;

    /// <summary>Localized kind and principal, e.g. "Role: accounting".</summary>
    public string Label => $"{(Kind == PrincipalKind.Role ? AdStrings.Access_Role : AdStrings.Access_User)}: {Principal}";

    /// <summary>The right as stored.</summary>
    public AccessEntry ToEntry() => new(Kind, Principal, Level.Level);
}

/// <summary>
/// Editor of the rights on one document (users and roles with a level). The host loads the stored
/// rights with <see cref="Load"/> and saves <see cref="Current"/> when <see cref="IsChanged"/>.
/// </summary>
public sealed partial class DocumentAccessViewModel : ObservableObject
{
    private IReadOnlyList<AccessEntry> loaded = [];

    [ObservableProperty]
    private KindChoice? newKind;

    [ObservableProperty]
    private string newPrincipal = string.Empty;

    [ObservableProperty]
    private LevelChoice? newLevel;

    /// <summary>Creates an empty editor.</summary>
    public DocumentAccessViewModel()
    {
        newKind = PrincipalKinds[0];
        newLevel = Levels[(int)AccessLevel.Read];
    }

    /// <summary>Access levels, ordered from none to delete.</summary>
    public IReadOnlyList<LevelChoice> Levels { get; } =
    [
        new(AccessLevel.None, AdStrings.Level_None),
        new(AccessLevel.Read, AdStrings.Level_Read),
        new(AccessLevel.Edit, AdStrings.Level_Edit),
        new(AccessLevel.Delete, AdStrings.Level_Delete),
    ];

    /// <summary>Kinds of principals for a new right.</summary>
    public IReadOnlyList<KindChoice> PrincipalKinds { get; } =
    [
        new(PrincipalKind.User, AdStrings.Access_User),
        new(PrincipalKind.Role, AdStrings.Access_Role),
    ];

    /// <summary>Rights as edited.</summary>
    public ObservableCollection<AccessRow> Rows { get; } = [];

    /// <summary>Rights as edited, in stored form.</summary>
    public IReadOnlyList<AccessEntry> Current => Rows.Select(r => r.ToEntry()).ToList();

    /// <summary>Whether the edited rights differ from the loaded ones.</summary>
    public bool IsChanged => !AccessEntries.SetEquals(Current, loaded);

    /// <summary>Localized label of a level.</summary>
    public string LevelLabel(AccessLevel level) => Levels[(int)level].Label;

    /// <summary>Shows the stored rights of a document.</summary>
    public void Load(IReadOnlyList<AccessEntry> rights)
    {
        Clear();
        loaded = rights;
        foreach (var right in rights)
        {
            Rows.Add(new AccessRow(right.Kind, right.Principal, Levels[(int)right.Level]));
        }
    }

    /// <summary>Removes everything (no document selected).</summary>
    public void Clear()
    {
        Rows.Clear();
        loaded = [];
        NewPrincipal = string.Empty;
    }

    [RelayCommand]
    private void Add()
    {
        if (string.IsNullOrWhiteSpace(NewPrincipal) || NewKind is not { } kind || NewLevel is null)
        {
            return;
        }

        var principal = NewPrincipal.Trim();
        if (Rows.FirstOrDefault(r => r.Kind == kind.Kind && string.Equals(r.Principal, principal, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            Rows.Remove(existing);
        }

        Rows.Add(new AccessRow(kind.Kind, principal, NewLevel));
        NewPrincipal = string.Empty;
    }

    [RelayCommand]
    private void Remove(AccessRow? row)
    {
        if (row is not null)
        {
            Rows.Remove(row);
        }
    }
}
