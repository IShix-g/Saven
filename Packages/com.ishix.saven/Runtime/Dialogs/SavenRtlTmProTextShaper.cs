#if RTL_TMPRO_ENABLED
using System;
using RTLTMPro;

namespace Saven
{
    [Serializable]
    public sealed class SavenRtlTmProTextShaper : ISavenRtlTextShaper
    {
        [NonSerialized] FastStringBuilder _buffer;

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
