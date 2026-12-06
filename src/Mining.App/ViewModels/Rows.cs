namespace Mining.App.ViewModels;

/// <summary>One ore in the target picker. Setting <see cref="IsTarget"/> updates the settings and saves.</summary>
public sealed class OreChoice : ObservableObject
{
    private readonly Action<OreChoice, bool> _changed;
    private bool _isTarget;

    public OreChoice(string name, bool isTarget, Action<OreChoice, bool> changed, Mining.Core.Ores.Rarity rarity = default)
    {
        Name = name;
        Rarity = rarity;
        _isTarget = isTarget;
        _changed = changed;
    }

    public string Name { get; }

    /// <summary>For the picker's colour dot and its order (rarest first).</summary>
    public Mining.Core.Ores.Rarity Rarity { get; }

    public bool IsTarget
    {
        get => _isTarget;
        set
        {
            if (_isTarget == value)
                return;
            _isTarget = value;
            Raise();
            _changed(this, value);
        }
    }
}

/// <summary>
/// One row of the refinery modifier table: the UEX value for the chosen station and the user's
/// override (blank = use UEX). The setter asks the view model, which accepts or rejects the text.
/// </summary>
public sealed class ModifierRow : ObservableObject
{
    private readonly Func<ModifierRow, string, bool> _accept;
    private string _overrideText;

    public ModifierRow(string ore, string uexText, string overrideText, Func<ModifierRow, string, bool> accept)
    {
        Ore = ore;
        UexText = uexText;
        _overrideText = overrideText;
        _accept = accept;
    }

    public string Ore { get; }
    public string UexText { get; }

    public string OverrideText
    {
        get => _overrideText;
        set
        {
            var text = (value ?? "").Trim();
            if (text == _overrideText)
                return;
            if (_accept(this, text))
                _overrideText = text;
            Raise();
        }
    }
}

/// <summary>One refinery method's base yield: the default and the user's value (blank = default).</summary>
public sealed class BaseYieldRow : ObservableObject
{
    private readonly Func<BaseYieldRow, string, bool> _accept;
    private string _overrideText;

    public BaseYieldRow(string method, string defaultText, string overrideText, Func<BaseYieldRow, string, bool> accept)
    {
        Method = method;
        DefaultText = defaultText;
        _overrideText = overrideText;
        _accept = accept;
    }

    public string Method { get; }
    public string DefaultText { get; }

    public string OverrideText
    {
        get => _overrideText;
        set
        {
            var text = (value ?? "").Trim();
            if (text == _overrideText)
                return;
            if (_accept(this, text))
                _overrideText = text;
            Raise();
        }
    }
}
