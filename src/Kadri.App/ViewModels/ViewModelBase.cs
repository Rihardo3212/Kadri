using CommunityToolkit.Mvvm.ComponentModel;
using Kadri.App.Localization;

namespace Kadri.App.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
    private readonly EventHandler _onLanguageChanged;

    protected ViewModelBase()
    {
        _onLanguageChanged = (_, _) => OnLanguageChanged();
        Loc.LanguageChanged += _onLanguageChanged;
    }

    protected static Loc Loc => Loc.Instance;

    /// <summary>Texts built in code are refreshed when the language changes.</summary>
    protected virtual void OnLanguageChanged() => OnPropertyChanged(string.Empty);

    /// <summary>For short-lived view models: stop following language changes.</summary>
    protected void StopFollowingLanguage() => Loc.LanguageChanged -= _onLanguageChanged;
}
