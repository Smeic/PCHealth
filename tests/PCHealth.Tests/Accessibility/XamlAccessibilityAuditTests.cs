using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace PCHealth.Tests.Accessibility;

/// <summary>
/// Auditoría automática de accesibilidad y Fluent Design 2 sobre todos los archivos XAML de PCHealth.App.
/// Verifica las reglas de la skill win-maintenance-csharp:
/// 1. Prohibido hardcodear colores (solo ThemeResource).
/// 2. Todo control interactivo e icono debe declarar AutomationProperties.Name (o AccessibilityView="Raw" si es decorativo).
/// 3. Controles de estado asíncrono (InfoBar) deben declarar AutomationProperties.LiveSetting.
/// 4. Toda Page debe declarar al menos un encabezado HeadingLevel="Level1".
/// </summary>
public sealed partial class XamlAccessibilityAuditTests
{
    private static readonly string[] ColorAttributes =
    [
        "Background", "Foreground", "BorderBrush", "Fill", "Stroke", "Color"
    ];

    private static readonly HashSet<string> InteractiveControls = new(StringComparer.Ordinal)
    {
        "Button", "ToggleButton", "ToggleSwitch", "CheckBox", "RadioButton",
        "ComboBox", "AutoSuggestBox", "TextBox", "PasswordBox", "NumberBox",
        "NavigationView", "NavigationViewItem", "ListView", "GridView", "Expander",
        "ProgressBar", "ProgressRing"
    };

    private static readonly HashSet<string> ForbiddenNamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        "Black", "White", "Red", "Green", "Blue", "Yellow", "Orange", "Gray", "Grey",
        "DarkGray", "LightGray", "Silver", "Navy", "Purple", "Maroon", "Teal", "Cyan", "Magenta"
    };

    [Fact]
    public void AllAppXamlFiles_MustNotContainHardcodedColors()
    {
        var xamlFiles = GetAppXamlFiles();
        xamlFiles.Should().NotBeEmpty("PCHealth.App debe contener archivos XAML.");

        var violations = new List<string>();

        foreach (var file in xamlFiles)
        {
            var doc = XDocument.Load(file);
            var relative = Path.GetFileName(file);

            foreach (var element in doc.Descendants())
            {
                foreach (var attr in element.Attributes())
                {
                    if (!ColorAttributes.Contains(attr.Name.LocalName, StringComparer.Ordinal))
                    {
                        continue;
                    }

                    var val = attr.Value.Trim();
                    if (HexColorRegex().IsMatch(val) || ForbiddenNamedColors.Contains(val))
                    {
                        violations.Add($"{relative} -> <{element.Name.LocalName} {attr.Name.LocalName}=\"{val}\"> usa color hardcodeado; usa ThemeResource.");
                    }
                }
            }
        }

        violations.Should().BeEmpty();
    }

    [Fact]
    public void AllAppXamlFiles_InteractiveControlsAndIconsMustDeclareAutomationProperties()
    {
        var xamlFiles = GetAppXamlFiles();
        var violations = new List<string>();

        foreach (var file in xamlFiles)
        {
            var doc = XDocument.Load(file);
            var relative = Path.GetFileName(file);

            foreach (var element in doc.Descendants())
            {
                var localName = element.Name.LocalName;

                if (InteractiveControls.Contains(localName))
                {
                    var hasName = HasAttribute(element, "AutomationProperties.Name") ||
                                  HasAttribute(element, "AutomationProperties.LabeledBy");

                    if (!hasName)
                    {
                        violations.Add($"{relative} -> <{localName}> carece de AutomationProperties.Name o LabeledBy.");
                    }
                }

                if (localName is "FontIcon" or "SymbolIcon" or "PathIcon")
                {
                    var hasName = HasAttribute(element, "AutomationProperties.Name");
                    var isRaw = string.Equals(
                        GetAttributeValue(element, "AutomationProperties.AccessibilityView"),
                        "Raw",
                        StringComparison.OrdinalIgnoreCase);

                    if (!hasName && !isRaw)
                    {
                        violations.Add($"{relative} -> <{localName}> debe declarar AutomationProperties.Name o AutomationProperties.AccessibilityView=\"Raw\".");
                    }
                }

                if (localName == "InfoBar")
                {
                    if (!HasAttribute(element, "AutomationProperties.LiveSetting"))
                    {
                        violations.Add($"{relative} -> <InfoBar> debe declarar AutomationProperties.LiveSetting.");
                    }
                }
            }

            if (doc.Root?.Name.LocalName == "Page")
            {
                var hasLevel1Heading = doc.Descendants().Any(e =>
                    string.Equals(
                        GetAttributeValue(e, "AutomationProperties.HeadingLevel"),
                        "Level1",
                        StringComparison.OrdinalIgnoreCase));

                if (!hasLevel1Heading)
                {
                    violations.Add($"{relative} -> Toda Page debe tener al menos un elemento con AutomationProperties.HeadingLevel=\"Level1\".");
                }
            }
        }

        violations.Should().BeEmpty();
    }

    private static string[] GetAppXamlFiles()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PCHealth.sln")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull("No se encontró PCHealth.sln en los directorios superiores.");

        var appDir = Path.Combine(dir!.FullName, "src", "PCHealth.App");
        return Directory
            .EnumerateFiles(appDir, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                        && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    private static bool HasAttribute(XElement element, string attributeLocalName) =>
        element.Attributes().Any(a => string.Equals(a.Name.LocalName, attributeLocalName, StringComparison.Ordinal));

    private static string? GetAttributeValue(XElement element, string attributeLocalName) =>
        element.Attributes()
            .FirstOrDefault(a => string.Equals(a.Name.LocalName, attributeLocalName, StringComparison.Ordinal))
            ?.Value;

    [GeneratedRegex(@"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();
}
