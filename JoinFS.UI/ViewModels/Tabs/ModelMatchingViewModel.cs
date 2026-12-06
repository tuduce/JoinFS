using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JoinFS.UI.Localization;
using JoinFS.UI.Models;
using JoinFS.UI.Services;
using JoinFS.UI.ViewModels.Overlays;

namespace JoinFS.UI.ViewModels.Tabs;

/// <summary>
/// One rule of the Model Matching table. The row lives as long as the rule does and is updated in place, so a refresh never
/// rebuilds what the user is looking at.
/// </summary>
public sealed partial class ModelRuleRowViewModel : ObservableObject
{
    private readonly ModelMatchingViewModel _owner;

    internal ModelRuleRowViewModel(ModelRule rule, ModelMatchingViewModel owner)
    {
        Original = rule.Original;
        IsDefault = rule.IsDefault;
        DisplayName = rule.IsDefault && rule.Label.Length > 0 ? Loc.F("Default: {0}", Loc.T(rule.Label)) : rule.Original;
        _substitute = rule.Substitute;
        _isAutomatic = rule.IsAutomatic;
        _via = rule.Via;
        IsRemovable = !rule.IsDefault;
        _owner = owner;
    }

    /// <summary>The rule's key: the model title, or for a default rule its class key ("Default:L1P")</summary>
    public string Original { get; }

    /// <summary>What the Original column shows: the model title, or for a default rule the translated kind of aircraft</summary>
    public string DisplayName { get; }

    public bool IsDefault { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubstituteText))]
    private string _substitute;

    /// <summary>A default rule whose model JoinFS chose itself; once the user picks one, Reset brings the automatic choice back.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResettable))]
    [NotifyPropertyChangedFor(nameof(Tag))]
    private bool _isAutomatic;

    /// <summary>For a default without a model of its own, the kind of aircraft it falls back to (English); empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tag))]
    private string _via;

    /// <summary>The small note next to a default's model: which kind of aircraft it falls back to, or that JoinFS chose it. Empty for a model the user set.</summary>
    public string Tag => !IsDefault ? "" : Via.Length > 0 ? Loc.F("via {0}", Loc.T(Via)) : IsAutomatic ? Loc.T("automatic") : "";

    /// <summary>The substitute, or for a default without any fitting installed model a note saying so</summary>
    public string SubstituteText => Substitute.Length > 0 ? Substitute : IsDefault ? Loc.T("None installed") : "";

    /// <summary>Only rules the user added can be removed; the built-in defaults can only be edited.</summary>
    public bool IsRemovable { get; }

    /// <summary>A default the user set can be reset to the automatic choice.</summary>
    public bool IsResettable => IsDefault && !IsAutomatic;

    internal void Update(ModelRule rule)
    {
        Substitute = rule.Substitute;
        IsAutomatic = rule.IsAutomatic;
        Via = rule.Via;
    }

    [RelayCommand]
    private Task Edit() => _owner.EditAsync(this);

    [RelayCommand]
    private void Remove() => _owner.Remove(this);
}

/// <summary>Model Matching tab: which model stands in for which. Edits go through the shared Substitute overlay.</summary>
public sealed partial class ModelMatchingViewModel : ObservableObject
{
    private readonly IModelCatalog _catalog;
    private readonly IShell _shell;
    private readonly Dictionary<string, ModelRuleRowViewModel> _rowsByOriginal = [];
    private string[] _filterWords = [];

    public ModelMatchingViewModel(IModelCatalog catalog, IShell shell)
    {
        _catalog = catalog;
        _shell = shell;
        Refresh();
    }

    public ObservableCollection<ModelRuleRowViewModel> Rows { get; } = [];

    /// <summary>How the models stand: how many are known, or that a scan is running. Empty when there is nothing to say.</summary>
    [ObservableProperty]
    private string _scanStatus = "";

    /// <summary>Words that narrow the table: a rule is listed when every word is in its original or its substitute model.</summary>
    [ObservableProperty]
    private string _filter = "";

    /// <summary>True when the filter leaves no rule to show.</summary>
    [ObservableProperty]
    private bool _isEmpty;

    partial void OnFilterChanged(string value)
    {
        _filterWords = value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Refresh();
    }

    private bool Matches(ModelRule rule) =>
        _filterWords.All(w => rule.Original.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                              || rule.Substitute.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                              || (rule.Label.Length > 0 && Loc.T(rule.Label).Contains(w, StringComparison.CurrentCultureIgnoreCase)));

    /// <summary>Reads the table again. Rules still there are updated in place; new ones get a row, ones gone lose theirs.</summary>
    public void Refresh()
    {
        List<ModelRuleRowViewModel> wanted = [];
        HashSet<string> seen = [];
        foreach (ModelRule rule in _catalog.GetRules())
        {
            if (!seen.Add(rule.Original))
                continue; // a model has one match; a repeat is a fault in the source
            if (_rowsByOriginal.TryGetValue(rule.Original, out ModelRuleRowViewModel? row) && row.IsRemovable == !rule.IsDefault)
                row.Update(rule);
            else
                _rowsByOriginal[rule.Original] = row = new ModelRuleRowViewModel(rule, this);
            if (Matches(rule))
                wanted.Add(row);
        }

        foreach (string gone in _rowsByOriginal.Keys.Except(seen).ToList())
            _rowsByOriginal.Remove(gone);

        CollectionSync.Reconcile(Rows, wanted);
        IsEmpty = wanted.Count == 0;
        ScanStatus = _catalog.ScanStatus;
    }

    internal async Task EditAsync(ModelRuleRowViewModel row)
    {
        ModelTarget target = new(row.Original, DisplayName: row.IsDefault ? row.DisplayName : "");
        ModelChoice? current = await _catalog.GetCurrentAsync(target);

        SubstituteViewModel overlay = new(target, current, _catalog);
        // What the overlay changes shows in the table as soon as it is closed.
        overlay.CloseRequested += (_, _) => Refresh();
        _shell.ShowOverlay(overlay);
    }

    internal void Remove(ModelRuleRowViewModel row)
    {
        _catalog.ClearSubstitute(new ModelTarget(row.Original));
        Refresh();
    }
}
