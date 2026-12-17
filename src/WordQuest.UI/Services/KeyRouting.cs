using System.Windows.Input;
using WordQuest.Domain;
using WordQuest.UI.ViewModels;

namespace WordQuest.UI.Services;

/// <summary>Спільна обробка клавіатурних скорочень для сторінок навчання та ігор.</summary>
public static class KeyRouting
{
    public static int? DigitIndex(Key key) => key switch
    {
        Key.D1 or Key.NumPad1 => 0,
        Key.D2 or Key.NumPad2 => 1,
        Key.D3 or Key.NumPad3 => 2,
        Key.D4 or Key.NumPad4 => 3,
        Key.D5 or Key.NumPad5 => 4,
        Key.D6 or Key.NumPad6 => 5,
        Key.D7 or Key.NumPad7 => 6,
        Key.D8 or Key.NumPad8 => 7,
        _ => null,
    };

    /// <summary>Повертає true, якщо клавішу оброблено сторінкою навчання.</summary>
    public static bool HandleStudy(StudyViewModel vm, Key key, bool ctrl)
    {
        if (!vm.IsStudying) return false;

        if (ctrl && key == Key.Z)
        {
            if (vm.ShowUndo && vm.UndoCommand.CanExecute(null)) vm.UndoCommand.Execute(null);
            return true;
        }
        if (key == Key.Escape)
        {
            vm.InterruptCommand.Execute(null);
            return true;
        }
        if (vm.AwaitingContinue)
        {
            if (key is Key.Enter or Key.Space)
            {
                vm.NextCommand.Execute(null);
                return true;
            }
            return false;
        }
        if (vm.ShowTyping)
        {
            if (key == Key.Enter)
            {
                if (vm.SubmitTypingCommand.CanExecute(null)) vm.SubmitTypingCommand.Execute(null);
                return true;
            }
            return false;
        }
        if (vm.ShowOptions)
        {
            if (DigitIndex(key) is int i)
            {
                vm.ChooseOption(i);
                return true;
            }
            return false;
        }
        if (vm.ShowRevealButton)
        {
            if (key is Key.Space or Key.Enter)
            {
                vm.RevealCommand.Execute(null);
                return true;
            }
            return false;
        }
        if (vm.ShowGradeButtons)
        {
            Grade? grade = key switch
            {
                Key.D1 or Key.NumPad1 => Grade.Again,
                Key.D2 or Key.NumPad2 => vm.IsPreview ? Grade.Good : Grade.Hard,
                Key.D3 or Key.NumPad3 => Grade.Good,
                Key.D4 or Key.NumPad4 => vm.IsPreview ? (Grade?)null : Grade.Easy,
                _ => null,
            };
            if (grade is not Grade g) return false;
            switch (g)
            {
                case Grade.Again: vm.GradeAgainCommand.Execute(null); break;
                case Grade.Hard: vm.GradeHardCommand.Execute(null); break;
                case Grade.Good: vm.GradeGoodCommand.Execute(null); break;
                case Grade.Easy: vm.GradeEasyCommand.Execute(null); break;
            }
            return true;
        }
        return false;
    }

    /// <summary>Повертає true, якщо клавішу оброблено сторінкою міні-ігор.</summary>
    public static bool HandleGames(GamesViewModel vm, Key key)
    {
        if (!vm.IsPlaying) return false;

        if (key == Key.Escape)
        {
            vm.Escape();
            return true;
        }
        if (vm.IsSurvivalTyping)
        {
            if (key == Key.Enter)
            {
                if (vm.SubmitSurvivalTypingCommand.CanExecute(null)) vm.SubmitSurvivalTypingCommand.Execute(null);
                return true;
            }
            return false;
        }
        if (vm.ShowOptions)
        {
            if (DigitIndex(key) is int i && i < vm.Options.Count)
            {
                vm.SelectOption(i);
                return true;
            }
        }
        return false;
    }
}
