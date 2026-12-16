namespace Saven
{
    /// <summary>Converts logical RTL text to the visual order used by Canvas text.</summary>
    public interface ISavenRtlTextShaper
    {
        /// <summary>Returns <paramref name="logicalText"/> in the visual order used for display.</summary>
        string Shape(string logicalText);
    }
}
