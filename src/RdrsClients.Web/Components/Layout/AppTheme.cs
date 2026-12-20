using MudBlazor;

namespace RdrsClients.Web.Components.Layout;

/// <summary>
/// shadcn/ui-style theme (zinc palette, Inter, flat bordered surfaces) for MudBlazor.
/// The finer details (radii, buttons, inputs, tabs, nav) are in wwwroot/app.css and read the palette's CSS variables,
/// so light and dark both follow from the two palettes below.
/// </summary>
public static class AppTheme
{
    public const string CookieName = "rdrs-theme";

    private static readonly string[] Font = ["Open Sans", "ui-sans-serif", "system-ui", "-apple-system", "Segoe UI", "Roboto", "Helvetica Neue", "Arial", "sans-serif"];

    // shadcn shadows: none on surfaces (they use borders), md on popovers/menus, lg on dialogs.
    private const string ShadowMd = "0 4px 6px -1px rgb(0 0 0 / 0.1), 0 2px 4px -2px rgb(0 0 0 / 0.1)";
    private const string ShadowLg = "0 10px 15px -3px rgb(0 0 0 / 0.1), 0 4px 6px -4px rgb(0 0 0 / 0.1)";

    public static readonly MudTheme Theme = new()
    {
        PaletteLight = new PaletteLight
        {
            Black = "#09090b",
            White = "#ffffff",
            Primary = "#18181b",
            PrimaryContrastText = "#fafafa",
            Secondary = "#71717a",
            Tertiary = "#3f3f46",
            Info = "#2563eb",
            Success = "#16a34a",
            Warning = "#d97706",
            Error = "#dc2626",
            Dark = "#18181b",
            TextPrimary = "#09090b",
            TextSecondary = "#71717a",
            TextDisabled = "#a1a1aa",
            ActionDefault = "#52525b",
            ActionDisabled = "#a1a1aa",
            ActionDisabledBackground = "#f4f4f5",
            Background = "#ffffff",
            BackgroundGray = "#f4f4f5",
            Surface = "#ffffff",
            AppbarBackground = "#ffffff",
            AppbarText = "#09090b",
            DrawerBackground = "#fafafa",
            DrawerText = "#3f3f46",
            DrawerIcon = "#71717a",
            LinesDefault = "#e4e4e7",
            LinesInputs = "#e4e4e7",
            TableLines = "#e4e4e7",
            TableStriped = "#fafafa",
            TableHover = "#f4f4f5",
            Divider = "#e4e4e7",
            DividerLight = "#f4f4f5",
            OverlayDark = "rgba(0,0,0,0.5)",
            Skeleton = "#f4f4f5",
            HoverOpacity = 0.04,
        },
        PaletteDark = new PaletteDark
        {
            Black = "#09090b",
            White = "#fafafa",
            Primary = "#fafafa",
            PrimaryContrastText = "#18181b",
            Secondary = "#a1a1aa",
            Tertiary = "#d4d4d8",
            Info = "#60a5fa",
            Success = "#22c55e",
            Warning = "#f59e0b",
            Error = "#f87171",
            Dark = "#27272a",
            TextPrimary = "#fafafa",
            TextSecondary = "#a1a1aa",
            TextDisabled = "#52525b",
            ActionDefault = "#a1a1aa",
            ActionDisabled = "#52525b",
            ActionDisabledBackground = "#27272a",
            Background = "#09090b",
            BackgroundGray = "#27272a",
            Surface = "#09090b",
            AppbarBackground = "#09090b",
            AppbarText = "#fafafa",
            DrawerBackground = "#0c0c0e",
            DrawerText = "#d4d4d8",
            DrawerIcon = "#a1a1aa",
            LinesDefault = "#27272a",
            LinesInputs = "#27272a",
            TableLines = "#27272a",
            TableStriped = "#0f0f12",
            TableHover = "#18181b",
            Divider = "#27272a",
            DividerLight = "#18181b",
            OverlayDark = "rgba(0,0,0,0.7)",
            Skeleton = "#27272a",
            HoverOpacity = 0.06,
        },
        Typography = new Typography
        {
            Default = new DefaultTypography { FontFamily = Font, FontSize = "0.875rem", LineHeight = "1.5", LetterSpacing = "normal" },
            H4 = new H4Typography { FontFamily = Font, FontSize = "1.75rem", FontWeight = "700", LetterSpacing = "-0.025em", LineHeight = "1.2" },
            H5 = new H5Typography { FontFamily = Font, FontSize = "1.5rem", FontWeight = "600", LetterSpacing = "-0.025em", LineHeight = "1.25" },
            H6 = new H6Typography { FontFamily = Font, FontSize = "1rem", FontWeight = "600", LetterSpacing = "-0.01em", LineHeight = "1.4" },
            Subtitle1 = new Subtitle1Typography { FontFamily = Font, FontSize = "0.95rem", FontWeight = "500" },
            Subtitle2 = new Subtitle2Typography { FontFamily = Font, FontSize = "0.875rem", FontWeight = "500" },
            Body1 = new Body1Typography { FontFamily = Font, FontSize = "0.875rem", LetterSpacing = "normal" },
            Body2 = new Body2Typography { FontFamily = Font, FontSize = "0.8125rem", LetterSpacing = "normal" },
            Button = new ButtonTypography { FontFamily = Font, FontSize = "0.875rem", FontWeight = "500", TextTransform = "none", LetterSpacing = "normal" },
            Caption = new CaptionTypography { FontFamily = Font, FontSize = "0.75rem", LetterSpacing = "normal" },
            Overline = new OverlineTypography { FontFamily = Font, FontSize = "0.75rem", FontWeight = "500", TextTransform = "none", LetterSpacing = "normal" },
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "8px",
            DrawerWidthLeft = "248px",
            AppbarHeight = "56px",
        },
        Shadows = new Shadow
        {
            Elevation = Enumerable.Range(0, 26).Select(i => i switch
            {
                < 4 => "none",
                < 16 => ShadowMd,
                _ => ShadowLg,
            }).ToArray(),
        },
    };
}
