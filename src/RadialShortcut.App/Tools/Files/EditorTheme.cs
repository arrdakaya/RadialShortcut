using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace RadialShortcut.App.Tools;

/// <summary>
/// The photo editor's controls: flat, compact and in the app's light or dark colors. WPF's own templates
/// light up pale blue under the mouse, which is unreadable in the dark theme.
/// </summary>
internal static class EditorTheme
{
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static Brush Panel => Hex(Palette.IsDark ? "#26292E" : "#F3F4F6");
    public static Brush Bar => Hex(Palette.IsDark ? "#2D3137" : "#FBFBFC");
    public static Brush Desk => Hex(Palette.IsDark ? "#17191C" : "#D9DCE1");
    public static Brush Field => Hex(Palette.IsDark ? "#1D2024" : "#FFFFFF");
    public static Brush Edge => Hex(Palette.IsDark ? "#3B4048" : "#D3D7DD");
    public static Brush Accent => Hex("#2F8CEB");

    private static Brush Hex(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    public static ResourceDictionary Styles()
    {
        var dark = Palette.IsDark;
        var xaml = Template
            .Replace("$text", dark ? "#E9EBEE" : "#1F2328")
            .Replace("$muted", dark ? "#9AA1AB" : "#626973")
            .Replace("$field", dark ? "#1D2024" : "#FFFFFF")
            .Replace("$button", dark ? "#383D45" : "#FFFFFF")
            .Replace("$hover", dark ? "#474D57" : "#E6EAF0")
            .Replace("$press", dark ? "#30343B" : "#D8DEE7")
            .Replace("$edge", dark ? "#454B55" : "#CDD2D9")
            .Replace("$bar", dark ? "#2D3137" : "#FBFBFC")
            .Replace("$accent", "#2F8CEB");
        return (ResourceDictionary)XamlReader.Parse(xaml);
    }

    /// <summary>A dark title bar on a dark window.</summary>
    public static void DarkTitle(Window window)
    {
        var on = Palette.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const string Template = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Style TargetType="ToolTip">
    <Setter Property="Background" Value="$bar"/><Setter Property="Foreground" Value="$text"/><Setter Property="BorderBrush" Value="$edge"/>
    <Setter Property="Padding" Value="8,4"/><Setter Property="FontSize" Value="12"/>
  </Style>
  <Style TargetType="Button">
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="Button">
        <Border x:Name="B" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="4" Padding="{TemplateBinding Padding}">
          <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="$accent"/></Trigger>
          <Trigger Property="IsPressed" Value="True"><Setter TargetName="B" Property="Opacity" Value="0.75"/></Trigger>
          <Trigger Property="IsEnabled" Value="False"><Setter TargetName="B" Property="Opacity" Value="0.4"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    <Setter Property="Background" Value="$button"/><Setter Property="Foreground" Value="$text"/><Setter Property="BorderBrush" Value="$edge"/>
    <Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="10,4"/><Setter Property="Focusable" Value="False"/>
    <Setter Property="FontSize" Value="12"/>
  </Style>
  <Style TargetType="ToggleButton">
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="ToggleButton">
        <Border x:Name="B" Background="{TemplateBinding Background}" BorderBrush="Transparent" BorderThickness="1" CornerRadius="4" Padding="{TemplateBinding Padding}">
          <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="B" Property="Background" Value="$hover"/></Trigger>
          <Trigger Property="IsChecked" Value="True"><Setter TargetName="B" Property="Background" Value="$accent"/><Setter Property="Foreground" Value="White"/></Trigger>
          <Trigger Property="IsEnabled" Value="False"><Setter TargetName="B" Property="Opacity" Value="0.35"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    <Setter Property="Background" Value="Transparent"/><Setter Property="Foreground" Value="$text"/><Setter Property="Focusable" Value="False"/>
    <Setter Property="Padding" Value="10,4"/><Setter Property="FontSize" Value="12"/>
  </Style>
  <Style TargetType="CheckBox">
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="CheckBox">
        <StackPanel Orientation="Horizontal" Background="Transparent">
          <Border x:Name="B" Width="16" Height="16" CornerRadius="3" Background="$field" BorderBrush="$edge" BorderThickness="1" VerticalAlignment="Center">
            <Path x:Name="C" Data="M3,7 L6,10 L11,4" Stroke="White" StrokeThickness="1.8" Visibility="Collapsed"/>
          </Border>
          <ContentPresenter Margin="6,0,0,0" VerticalAlignment="Center"/>
        </StackPanel>
        <ControlTemplate.Triggers>
          <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="$accent"/></Trigger>
          <Trigger Property="IsChecked" Value="True"><Setter TargetName="B" Property="Background" Value="$accent"/><Setter TargetName="C" Property="Visibility" Value="Visible"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    <Setter Property="Foreground" Value="$text"/><Setter Property="Focusable" Value="False"/><Setter Property="FontSize" Value="12"/><Setter Property="VerticalAlignment" Value="Center"/>
  </Style>
  <Style TargetType="TextBox">
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="TextBox">
        <Border x:Name="B" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="4">
          <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" Focusable="False"/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="$accent"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    <Setter Property="Background" Value="$field"/><Setter Property="Foreground" Value="$text"/><Setter Property="CaretBrush" Value="$text"/><Setter Property="BorderBrush" Value="$edge"/>
    <Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="4,3"/><Setter Property="FontSize" Value="12"/>
  </Style>
  <Style TargetType="Slider">
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="Slider">
        <Grid Background="Transparent" Height="18">
          <Border Height="4" CornerRadius="2" Background="{TemplateBinding Background}" VerticalAlignment="Center" Margin="6,0"/>
          <Track x:Name="PART_Track">
            <Track.DecreaseRepeatButton><RepeatButton Command="Slider.DecreaseLarge" Opacity="0" Focusable="False"/></Track.DecreaseRepeatButton>
            <Track.IncreaseRepeatButton><RepeatButton Command="Slider.IncreaseLarge" Opacity="0" Focusable="False"/></Track.IncreaseRepeatButton>
            <Track.Thumb>
              <Thumb Width="13" Height="13" Focusable="False">
                <Thumb.Template><ControlTemplate TargetType="Thumb">
                  <Ellipse x:Name="E" Fill="$text" Stroke="$bar" StrokeThickness="1.5"/>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="E" Property="Fill" Value="$accent"/></Trigger>
                    <Trigger Property="IsDragging" Value="True"><Setter TargetName="E" Property="Fill" Value="$accent"/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate></Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </Grid>
      </ControlTemplate></Setter.Value></Setter>
    <Setter Property="Background" Value="$edge"/><Setter Property="Focusable" Value="False"/><Setter Property="IsMoveToPointEnabled" Value="True"/>
  </Style>
  <Style TargetType="ComboBoxItem">
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="ComboBoxItem">
        <Border x:Name="B" Background="Transparent" Padding="8,4" CornerRadius="3"><ContentPresenter/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="B" Property="Background" Value="$hover"/></Trigger>
          <Trigger Property="IsSelected" Value="True"><Setter TargetName="B" Property="Background" Value="$accent"/><Setter Property="Foreground" Value="White"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    <Setter Property="Foreground" Value="$text"/><Setter Property="FontSize" Value="12"/>
  </Style>
  <Style TargetType="ComboBox">
    <Setter Property="ItemsPanel"><Setter.Value><ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate></Setter.Value></Setter>
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="ComboBox">
        <Grid>
          <ToggleButton ClickMode="Press" Focusable="False" IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
            <ToggleButton.Template><ControlTemplate TargetType="ToggleButton">
              <Border x:Name="B" Background="$field" BorderBrush="$edge" BorderThickness="1" CornerRadius="4">
                <Path Data="M0,0 L4,4 L8,0" Stroke="$muted" StrokeThickness="1.4" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,8,0"/>
              </Border>
              <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="$accent"/></Trigger></ControlTemplate.Triggers>
            </ControlTemplate></ToggleButton.Template>
          </ToggleButton>
          <ContentPresenter Content="{TemplateBinding SelectionBoxItem}" Margin="8,4,22,4" VerticalAlignment="Center" IsHitTestVisible="False"/>
          <Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" AllowsTransparency="True" Focusable="False">
            <Border Background="$bar" BorderBrush="$edge" BorderThickness="1" CornerRadius="5" Padding="3" MinWidth="{TemplateBinding ActualWidth}" MaxHeight="{TemplateBinding MaxDropDownHeight}">
              <ScrollViewer CanContentScroll="True"><ItemsPresenter/></ScrollViewer>
            </Border>
          </Popup>
        </Grid>
      </ControlTemplate></Setter.Value></Setter>
    <Setter Property="Foreground" Value="$text"/><Setter Property="Focusable" Value="False"/><Setter Property="FontSize" Value="12"/>
  </Style>
  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="9"/><Setter Property="MinWidth" Value="9"/>
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="ScrollBar">
        <Track x:Name="PART_Track" IsDirectionReversed="True">
          <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0" Focusable="False"/></Track.DecreaseRepeatButton>
          <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0" Focusable="False"/></Track.IncreaseRepeatButton>
          <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="$edge" CornerRadius="3" Margin="2,0"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        </Track>
      </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>
""";
}
