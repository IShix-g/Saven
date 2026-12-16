#if RTL_TMPRO_ENABLED
using System;
using RTLTMPro;

namespace Saven
{
    /// <summary>Shapes right-to-left text for Canvas dialogs with the RTLTMPro package.</summary>
    /// <remarks>Available when RTLTMPro 4.0.0 or later is installed. Pass it to <see cref="SavenCanvasDialogPresenter"/>
    /// or <see cref="SavenManager.Register(ISavenRtlTextShaper)"/>.</remarks>
    [Serializable]
    public sealed class SavenRtlTmProTextShaper : ISavenRtlTextShaper
    {
        [NonSerialized] FastStringBuilder _buffer;

        /// <summary>Converts the text with RTLTMPro's <c>RTLSupport.FixRTL</c>, preserving numbers and leaving text tags unprocessed.</summary>
        public string Shape(string logicalText)
        {
            _buffer ??= new FastStringBuilder(RTLSupport.DefaultBufferSize);
            _buffer.Clear();
            RTLSupport.FixRTL(logicalText, _buffer, farsi: false, fixTextTags: false, preserveNumbers: true);
            return _buffer.ToString();
        }
    }
}
#endif
