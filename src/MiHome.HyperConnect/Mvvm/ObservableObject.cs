using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace MiHome.HyperConnect.Mvvm;

/// <summary>最小 MVVM 基类（不引入第三方依赖，保持与仓库现有零第三方依赖风格一致）。</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>
    /// 创建异步命令并登记到当前 VM：宿主属性变化时自动重算 <see cref="ICommand.CanExecute"/>。
    /// 不登记的话，依赖 <c>SelectedDevice</c> / <c>IsBusy</c> 的按钮会一直停留在创建时的禁用状态。
    /// </summary>
    protected AsyncRelayCommand TrackAsync(Func<Task> execute, Func<bool>? canExecute = null, Action<Exception>? onError = null)
        => new AsyncRelayCommand(this, execute, canExecute, onError);
}

/// <summary>同步命令。</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private readonly ObservableObject? _owner;
    private readonly string[] _dependentProperties;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
        : this(execute, canExecute, null, [])
    {
    }

    private RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute, ObservableObject? owner, string[] dependentProperties)
    {
        _execute = execute;
        _canExecute = canExecute;
        _owner = owner;
        _dependentProperties = dependentProperties;
    }

    /// <summary>把命令绑定到宿主 VM：指定属性变化时自动重新计算 CanExecute。</summary>
    public static RelayCommand Create(ObservableObject owner, Action execute, params string[] dependentProperties)
    {
        var command = new RelayCommand(_ => execute(), null, owner, dependentProperties);
        if (dependentProperties.Length > 0)
        {
            owner.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is not null && dependentProperties.Contains(e.PropertyName))
                {
                    command.RaiseCanExecuteChanged();
                }
            };
        }

        return command;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => _execute(parameter);

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>异步命令：执行期间自动互斥，异常通过回调抛给 UI。</summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly Action<Exception>? _onError;
    private bool _running;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null, Action<Exception>? onError = null)
    {
        _execute = execute;
        _canExecute = canExecute;
        _onError = onError;
    }

    /// <summary>绑定宿主 VM：任意属性变化都会重新计算一次 CanExecute。</summary>
    public AsyncRelayCommand(ObservableObject owner, Func<Task> execute, Func<bool>? canExecute = null, Action<Exception>? onError = null)
        : this(execute, canExecute, onError)
    {
        if (canExecute is null)
        {
            return;
        }

        owner.PropertyChanged += (_, _) => RaiseCanExecuteChanged();
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_running && (_canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (_running)
        {
            return;
        }

        _running = true;
        RaiseCanExecuteChanged();
        try
        {
            await _execute().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
        finally
        {
            _running = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
