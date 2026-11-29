// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

using Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using System.Collections.Generic;
using System.IO;

namespace Desktop.UserControls;

public sealed partial class MangasGridView : UserControl
{
    public static readonly DependencyProperty MangaSourceProperty = DependencyProperty.Register(
        nameof(MangaSource),
        typeof(IEnumerable<Manga>), // ✅ 改为强类型
        typeof(MangasGridView),
        new PropertyMetadata(null)
    );

    public IEnumerable<Manga> MangaSource
    {
        get => (IEnumerable<Manga>)GetValue(MangaSourceProperty);
        set => SetValue(MangaSourceProperty, value);
    }

    public MangasGridView()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty ItemTemplateIndexProperty =
        DependencyProperty.Register(
            nameof(ItemTemplateIndex),
            typeof(string),
            typeof(MangasGridView),
            new PropertyMetadata("Template0", OnItemTemplateIndexChanged)
        );

    public string ItemTemplateIndex
    {
        get => (string)GetValue(ItemTemplateIndexProperty);
        set => SetValue(ItemTemplateIndexProperty, value);
    }

    private static void OnItemTemplateIndexChanged(
        DependencyObject d,
        DependencyPropertyChangedEventArgs e
    )
    {
        if (d is MangasGridView control && e.NewValue is string templateKey)
        {
            if (
                control.Resources.TryGetValue(templateKey, out var resource)
                && resource is DataTemplate dt
            )
                control.gridview.ItemTemplate = dt;
            else
                System.Diagnostics.Debug.WriteLine(
                    $"[MangasGridView] Warning: DataTemplate '{templateKey}' not found in Resources."
                );
        }
    }

    public static readonly DependencyProperty MangaOperationViewModelProperty =
        DependencyProperty.Register(
            nameof(MangaOperationViewModel),
            typeof(MangaOperationViewModel),
            typeof(MangasGridView),
            new PropertyMetadata(null)
        );

    public MangaOperationViewModel MangaOperationViewModel
    {
        get => (MangaOperationViewModel)GetValue(MangaOperationViewModelProperty);
        set => SetValue(MangaOperationViewModelProperty, value);
    }

    private void Grid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is Grid { DataContext: Manga manga })
            // 直接调用，交给 ViewModel 里的 Exited 事件去处理重载
            MangaOperationViewModel.OpenWithCommand.Execute((manga, null));
    }


    private void MenuFlyout_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout { DataContext: Manga manga } flyout) return;


        if (flyout.Items.SingleOrDefault(x => x.Tag is "LocateItem") is MenuFlyoutItem { } locate)
        {
            locate.Command = MangaOperationViewModel.LocateMangaInFolderCommand;
            locate.CommandParameter = manga;
        }

        if (flyout.Items.SingleOrDefault(x => x.Tag is "OverviewInformation") is MenuFlyoutItem { } overview)
        {
            overview.Command = MangaOperationViewModel.ContentDialogCreater.OverviewInformationCommand;
            overview.CommandParameter = manga;
        }

        if (flyout.Items.SingleOrDefault(x => x.Tag is "Rename") is MenuFlyoutItem { } rename)
        {
            rename.Command = MangaOperationViewModel.RenameMangaCommand;
            rename.CommandParameter = manga;
        }

        if (flyout.Items.SingleOrDefault(x => x.Name is "Export") is MenuFlyoutItem { } export)
        {
            export.Command = MangaOperationViewModel.ContentDialogCreater.ExportAsPDFCommand;
            export.CommandParameter = manga;
        }

        if (flyout.Items.SingleOrDefault(x => x.Name is "Delete") is MenuFlyoutItem { } delete)
        {
            delete.Command = MangaOperationViewModel.DeleteCommand;
            delete.CommandParameter = manga;
        }
    }

    private void openwith_Loading(FrameworkElement sender, object args)
    {
        if (sender is not MenuFlyoutSubItem { DataContext: Manga manga } subItem) return;

        // if (subItem.Parent is not MenuFlyout flyout) return;
        //var manga = TryGetMangaFromFlyout(flyout);


        subItem.Items.Clear();
        var ways = MangaOperationViewModel.ExePaths;

        foreach (var way in ways)
        {
            var item = new MenuFlyoutItem { Text = Path.GetFileNameWithoutExtension(way) };
            subItem.Items.Add(item);

            item.Click += (_, _) =>
            {
                // 这里已捕获当前 manga，不再依赖 DataContext
                MangaOperationViewModel.OpenWithCommand.Execute((manga, null));
            };
        }
    }

    private void moveto_Loading(FrameworkElement sender, object args)
    {
        if (sender is not MenuFlyoutSubItem { DataContext: Manga manga } subItem) return;


        subItem.Items.Clear();
        var ways = MangaOperationViewModel.MangasGroups;

        foreach (var way in ways)
        {
            var item = new MenuFlyoutItem { Text = way.FolderPath };
            subItem.Items.Add(item);

            if (way.FolderPath == manga.FolderPath)
            {
                item.IsEnabled = false;
                continue;
            }

            item.Click += async (_, _) =>
                await MangaOperationViewModel.MoveManga(manga, way);
        }
    }
}