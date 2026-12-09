using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Editor
{
    sealed class SavenSaveFileViewerHelpWindow : EditorWindow
    {
        const string _helpTitle = "Save File Viewer Help";

        public static void Open()
        {
            var window = GetWindow<SavenSaveFileViewerHelpWindow>(true, _helpTitle);
            window.minSize = new Vector2(560, 260);
            var bounds = window.position;
            if (bounds.width < 640)
            {
                bounds.width = 640;
                window.position = bounds;
            }
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            var scroll = new ScrollView();
            scroll.style.flexGrow = 1;
            scroll.contentContainer.style.paddingTop = 16;
            scroll.contentContainer.style.paddingBottom = 16;
            scroll.contentContainer.style.paddingLeft = 20;
            scroll.contentContainer.style.paddingRight = 20;
            rootVisualElement.Add(scroll);

            AddHeading(_helpTitle, 18, 0);
            AddText("Use the Save File Viewer to inspect save data and edit saved values when needed.");

            AddHeading("Getting started");
            AddText("To get started, enter Play Mode and save your game or load an existing save. The Viewer can only open existing save files.");
            AddText("Use the toolbar lock to prevent edits, saves, and snapshot restores or deletions. You can still view data and create snapshots. The Viewer remembers the lock state for this project.");

            AddHeading("Outside Play Mode");
            AddText("Select a save file and turn on Edit Mode to change values. Click Save to write the changes to the file.");

            AddHeading("In Play Mode");
            AddText("The Viewer shows the current values in the running game. These values are read-only.");

            AddHeading("Editable types");
            AddTypes("Strings, booleans, and enums", "string", "bool", "enum");
            AddTypes("Integers", "sbyte", "byte", "short", "ushort", "int", "uint", "long", "ulong");
            AddTypes("Numbers with fractional values", "float", "double", "decimal");
            AddText("Unity’s JsonUtility does not support decimal. In arrays and lists, you can edit existing elements of supported types. The number of elements is fixed.");

            void AddHeading(string text, int fontSize = 13, int topMargin = 14)
            {
                var heading = AddText(text);
                heading.style.fontSize = fontSize;
                heading.style.marginTop = topMargin;
                heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            }

            Label AddText(string text)
            {
                var label = new Label(text);
                label.selection.isSelectable = true;
                label.style.whiteSpace = WhiteSpace.Normal;
                label.style.marginBottom = 4;
                scroll.Add(label);
                return label;
            }

            void AddTypes(string description, params string[] types)
            {
                AddText(description);
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.flexWrap = Wrap.Wrap;
                row.style.marginBottom = 5;
                scroll.Add(row);

                var background = EditorGUIUtility.isProSkin ? new Color(.25f, .25f, .25f) : new Color(.73f, .73f, .73f);
                foreach (var type in types)
                {
                    var label = new Label(type);
                    label.selection.isSelectable = true;
                    label.style.backgroundColor = background;
                    label.style.unityFontStyleAndWeight = FontStyle.Bold;
                    label.style.paddingLeft = label.style.paddingRight = 6;
                    label.style.paddingTop = label.style.paddingBottom = 2;
                    label.style.marginRight = 4;
                    label.style.marginBottom = 3;
                    row.Add(label);
                }
            }
        }
    }
}
