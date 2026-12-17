using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WordQuest.UI.Services;
using WordQuest.UI.ViewModels;

namespace WordQuest.UI.Views;

public partial class GamesView : UserControl
{
    private GamesViewModel? _vm;

    public GamesView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => FocusSelf();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = DataContext as GamesViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnVmPropertyChanged;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) FocusSelf();
    }

    private void FocusSelf()
    {
        if (!IsVisible) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_vm is not null && _vm.IsPlaying && _vm.ShowTyping) GameTypingBox.Focus();
            else Focus();
        });
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        if (e.PropertyName is nameof(GamesViewModel.IsPlaying) or nameof(GamesViewModel.ShowTyping)
            or nameof(GamesViewModel.IsSurvivalTyping) or nameof(GamesViewModel.QuestionWord) or nameof(GamesViewModel.IsGameOver))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_vm is null) return;
                if (_vm.IsPlaying && _vm.ShowTyping) GameTypingBox.Focus();
                else if (_vm.IsPlaying || _vm.IsHub || _vm.IsGameOver) Focus();
            });
        }
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (KeyRouting.HandleGames(_vm, e.Key)) e.Handled = true;
    }
}
