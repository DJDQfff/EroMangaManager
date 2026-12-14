namespace Core.Interfaces;

/// <summary>
/// 替代原 Frame 导航的 <c>OnNavigatedTo</c>：由 MainPage 在切换页面后手动调用，
/// 用于把导航参数传给页面（等价于 WinUI Frame.Navigate 的 parameter 参数）。
/// </summary>
public interface IPageNavigatedToCall
{
    /// <summary>页面被导航到时调用，参数为导航携带的数据（可为 null）。</summary>
    Task OnNavigatedToAsync(object? parameter);
}
