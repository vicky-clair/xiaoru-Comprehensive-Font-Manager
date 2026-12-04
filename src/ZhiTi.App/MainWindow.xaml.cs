using Microsoft.UI;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace ZhiTi.App;

/// <summary>
/// 主窗口：配置 Mica BaseAlt 背景材质、扩展自定义标题栏、原生任务栏图标，并与页面浅/深色主题同步窗口按钮前景色。
/// </summary>
public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Shell.TitleBarElement);
        Shell.WindowHandleProvider = () => WindowNative.GetWindowHandle(this);
        Shell.OnThemeApplied = UpdateCaptionButtons;

        AppWindow.Title = "Xiaoru Comprehensive Font Manager — 企业级综合字体管理与合规平台";
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }
        AppWindow.Resize(new SizeInt32(1420, 880));
    }

    private void UpdateCaptionButtons(ElementTheme theme)
    {
        var tb = AppWindow.TitleBar;
        if (theme == ElementTheme.Dark)
        {
            tb.ButtonForegroundColor = Colors.White;
            tb.ButtonHoverForegroundColor = Colors.White;
            tb.ButtonHoverBackgroundColor = Color.FromArgb(24, 255, 255, 255);
            tb.ButtonInactiveForegroundColor = Color.FromArgb(140, 255, 255, 255);
        }
        else
        {
            tb.ButtonForegroundColor = Color.FromArgb(255, 24, 26, 31);
            tb.ButtonHoverForegroundColor = Color.FromArgb(255, 16, 18, 22);
            tb.ButtonHoverBackgroundColor = Color.FromArgb(18, 0, 0, 0);
            tb.ButtonInactiveForegroundColor = Color.FromArgb(120, 24, 26, 31);
        }
    }
}
