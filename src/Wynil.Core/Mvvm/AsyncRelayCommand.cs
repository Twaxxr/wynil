using System.Windows.Input;

namespace Wynil.Core.Mvvm;

public class AsyncRelayCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<bool>? _canExecute;
    private bool _executing;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null) : this(_ => execute(), canExecute) { }

    protected AsyncRelayCommand(Func<object?, Task> execute, Func<bool>? canExecute)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <summary>Receives command failures. <see cref="Execute"/> is async void, so an unobserved exception would end the process.</summary>
    public static event EventHandler<Exception>? UnhandledException;

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => !_executing && (_canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        _executing = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try { await _execute(parameter); }
        catch (Exception exception) when (UnhandledException is not null) { UnhandledException.Invoke(this, exception); }
        finally
        {
            _executing = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>A command that acts on the item passed as its parameter, and ignores anything else.</summary>
public sealed class AsyncRelayCommand<T>(Func<T, Task> execute) : AsyncRelayCommand(parameter => parameter is T item ? execute(item) : Task.CompletedTask, null);
