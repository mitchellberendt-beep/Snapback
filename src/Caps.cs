using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Snapback;

/// <summary>The look of all text: one font, shown in capitals. Only the drawing changes. File names, searches and saved names keep their own letters.</summary>
public static class Caps
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI"), Slant = new("Segoe UI");
    /// <summary>Clip, folder and project names are shown in capitals. Everything else keeps its normal case.</summary>
    public static string Up(string s) => s.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
    /// <summary>Quiet notes and hints in italics.</summary>
    public static T Note<T>(T t) where T : TextBlock { t.FontFamily = Slant; t.FontStyle = FontStyles.Italic; return t; }
}
