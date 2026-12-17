using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WordQuest.UI.Services;
using WordQuest.UI.ViewModels;

namespace WordQuest.UI.Views;

public partial class StudyView : UserControl
{
    private StudyViewModel? _vm;

    public StudyView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => FocusSelf();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = DataContext as StudyViewModel;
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
            if (_vm is null) return;
            if (_vm.IsStudying && _vm.ShowTyping) TypingBox.Focus();
            else Focus();
        });
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        if (e.PropertyName is nameof(StudyViewModel.AwaitingContinue) or nameof(StudyViewModel.Word)
            or nameof(StudyViewModel.IsStudying) or nameof(StudyViewModel.IsSummary) or nameof(StudyViewModel.IsRevealed))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_vm is null) return;
                if (_vm.IsStudying && !_vm.AwaitingContinue && _vm.ShowTyping) TypingBox.Focus();
                else if (_vm.IsStudying && _vm.AwaitingContinue) Focus();
                else if (_vm.IsStudying && !_vm.ShowTyping) Focus();
            });
        }
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (KeyRouting.HandleStudy(_vm, e.Key, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
            e.Handled = true;
    }
}
