using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Saven.Internal.Rtl;
using UnityEngine;
using UnityEngine.UI;

namespace Saven
{
    // The Canvas Text generator lays out glyphs left to right. Wrap each logical paragraph first,
    // then give it shaped glyphs in visual order, one line at a time.
    sealed class SavenCanvasRtlText : IDisposable
    {
        static readonly Regex s_wrapSpaces = new("[ \t]+", RegexOptions.CultureInvariant);
        readonly FastStringBuilder _shaped = new(RTLSupport.DefaultBufferSize);
        readonly TextGenerator _measure = new();

        public string Format(Text label, string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            var result = new StringBuilder(text.Length);
            var width = label.rectTransform.rect.width;
            var settings = label.GetGenerationSettings(Vector2.zero);
            var paragraphs = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int index = 0; index < paragraphs.Length; index++)
            {
                if (index != 0)
                    result.Append('\n');

                var visual = Shape(paragraphs[index]);
                if (width <= 0 || Fits(visual))
                {
                    result.Append(visual);
                    continue;
                }

                var line = string.Empty;
                foreach (var word in s_wrapSpaces.Split(paragraphs[index].Trim(' ', '\t')))
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (Fits(Shape(candidate)))
                    {
                        line = candidate;
                        continue;
                    }

                    if (line.Length > 0)
                    {
                        result.Append(Shape(line)).Append('\n');
                        line = string.Empty;
                    }

                    if (Fits(Shape(word)))
                    {
                        line = word;
                        continue;
                    }

                    var elements = StringInfo.GetTextElementEnumerator(word);
                    while (elements.MoveNext())
                    {
                        var element = elements.GetTextElement();
                        if (line.Length > 0 && !Fits(Shape(line + element)))
                        {
                            result.Append(Shape(line)).Append('\n');
                            line = string.Empty;
                        }

                        line += element;
                    }
                }

                result.Append(Shape(line));
            }

            return result.ToString();

            bool Fits(string visual) => _measure.GetPreferredWidth(visual, settings) <= width * label.pixelsPerUnit;
        }

        public void Dispose() => ((IDisposable)_measure).Dispose();

        string Shape(string logical)
        {
            _shaped.Clear();
            RTLSupport.FixRTL(logical, _shaped, farsi: false, fixTextTags: false, preserveNumbers: true);
            return _shaped.ToString();
        }
    }
}
