namespace Saven
{
    /// <summary>Converts logical RTL text to the visual order used by Canvas text.</summary>
    public interface ISavenRtlTextShaper
    {
        string Shape(string logicalText);
    }
}
