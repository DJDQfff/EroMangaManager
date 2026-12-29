// https://go.microsoft.com/fwlink/?LinkId=234238 上介绍了“空白页”项模板

namespace Desktop.Views;

/// <summary>
/// 可用于自身或导航至 Frame 内部的空白页。
/// </summary>
public sealed partial class CommonSettingPage : Page
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel),
        typeof(SettingViewModel),
        typeof(CommonSettingPage),
        new PropertyMetadata(null)
    );

    // 2. 包装属性
    public SettingViewModel ViewModel
    {
        get => (SettingViewModel)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>
    /// 一般设置页面
    /// </summary>
    public CommonSettingPage(
        SettingViewModel settingViewModel,
        ContentDialogCreater creater,
        MangaIO mangaIO
    )
    {
        InitializeComponent();
        ViewModel = settingViewModel;
        ManageMangaOpenWay3Setting.ContentDialogCreater = creater;
        DeleteModeCard.Description = GetDeleteModeDescription(mangaIO);
    }

    private static string GetDeleteModeDescription(MangaIO mangaIO)
    {
        var loader = StringsExtension.ResourceLoader;

        if (mangaIO.SupportsTrash)
            return loader.GetString(nameof(StringsEnum.DeleteModeDisabled)) ?? string.Empty;

        var missingLibrary = mangaIO.TrashMissingLibrary;
        if (!string.IsNullOrEmpty(missingLibrary))
        {
            var format = loader.GetString(nameof(StringsEnum.TrashMissingLibrary));
            if (!string.IsNullOrEmpty(format))
                return string.Format(format, missingLibrary);
        }

        return loader.GetString(nameof(StringsEnum.TrashUnsupported)) ?? string.Empty;
    }
}