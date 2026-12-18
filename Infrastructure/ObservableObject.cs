using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace IFCViewerApp.Infrastructure;

/// <summary>База ViewModel: уведомляет WPF о смене значений, используемых в Binding.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>
    /// Обновляет поле только при изменении значения. CallerMemberName подставляет имя
    /// вызывающего свойства; возвращаемый bool сообщает, изменилось ли поле.
    /// </summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
    // Вычисляемые свойства требуют отдельных уведомлений: WPF не выводит их зависимости.
    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
