using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MiHome.Desktop.Infrastructure;

/// <summary>最小可用的属性变更通知基类。</summary>
/// <remarks>
/// 桌面端只需要「改一个字段、通知一个属性」这一件事，引入整套 MVVM 框架反而更重；
/// 需要的时候再换 <c>CommunityToolkit.Mvvm</c> 也不影响调用方。
/// </remarks>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>触发属性变更通知。</summary>
    protected void Raise([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>写入字段并在值变化时通知。</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(propertyName);
        return true;
    }
}
