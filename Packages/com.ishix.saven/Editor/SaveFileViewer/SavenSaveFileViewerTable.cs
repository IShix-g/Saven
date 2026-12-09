using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Editor
{
    sealed partial class SavenSaveFileViewerTable
    {
        const int _rowHeight = 24;
        const int _treePadding = 8;
        const int _treeIndent = 22;
        const int _treeToggleWidth = 18;
        const int _treeToggleGap = 2;
        const int _treeFolderOffset = _treeToggleWidth + _treeToggleGap;
        const int _maxVisualDepth = 10;

        readonly List<SavenSaveDataRow> _rows = new();
        readonly HashSet<SavenSaveDataRow> _edits = new();
        readonly HashSet<string> _expanded = new();
        SavenSaveDataRow _root;
        SavenSaveDataRow _inlineEditRow;
        bool _hasInlineEdits;
        readonly VisualElement _host;
        readonly MultiColumnListView _table;
        readonly Button _collapseAll;
        readonly Label _hoverPencil;
        bool _editingAllowed;
        bool _editModeEnabled;

        public SavenSaveFileViewerTable(VisualElement host)
        {
            _host = host;
            SearchBar = MakeSearchBar();
            _collapseAll = MakeCollapseAllButton();
            _table = new MultiColumnListView
            {
                itemsSource = _rows,
                selectionType = SelectionType.None,
                fixedItemHeight = _rowHeight
            };
            _table.style.flexGrow = 1;
            _table.columns.Add(new Column
            {
                name = "field", title = "Field", width = 250,
                makeHeader = MakeFieldHeader,
                makeCell = MakeFieldCell, bindCell = BindFieldCell,
                unbindCell = (element, _) => element.userData = null
            });
            _table.columns.Add(new Column
            {
                name = "type", title = "Type", width = 120,
                makeCell = MakeTypeCell, bindCell = BindTypeCell
            });
            _table.columns.Add(new Column
            {
                name = "value", title = "Value", stretchable = true, width = 240,
                makeCell = MakeValueCell, bindCell = BindValueCell,
                unbindCell = (cell, _) =>
                {
                    HideHoverPencil(cell);
                    if (ReferenceEquals(_inlineEditRow, cell.userData))
                        _inlineEditRow = null;
                    cell.userData = null;
                }
            });

            _hoverPencil = new Label("✎") { pickingMode = PickingMode.Ignore };
            _hoverPencil.style.position = Position.Absolute;
            _hoverPencil.style.width = 24;
            _hoverPencil.style.height = _rowHeight;
            _hoverPencil.style.fontSize = 19;
            _hoverPencil.style.unityTextAlign = TextAnchor.MiddleCenter;
            _hoverPencil.style.display = DisplayStyle.None;
        }

        public event Action EditsChanged;

        public VisualElement SearchBar { get; }
        public VisualElement View => _table;
        public VisualElement HoverPencil => _hoverPencil;
        public bool HasEdits => _edits.Count != 0;
        public bool HasInlineEdits => _hasInlineEdits;

        public void SetEditingAllowed(bool allowed)
        {
            if (_editingAllowed == allowed)
                return;

            _editingAllowed = allowed;
            _table.RefreshItems();
        }

        public void SetEditMode(bool enabled)
        {
            _editModeEnabled = enabled;
            _inlineEditRow = null;
            _table.RefreshItems();
        }

        public void ClearDocument()
        {
            _inlineEditRow = null;
            _hasInlineEdits = false;
            _root = null;
            _searchDirty = true;
            _edits.Clear();
        }

        public void ClearExpansion() => _expanded.Clear();

        public void SetRoot(SavenSaveDataRow root, bool refreshSearch = true)
        {
            _root = root;
            _searchDirty = true;
            if (refreshSearch)
                RefreshSearchResults();
            else if (_searchQuery.Length != 0 && _searchMatches.Count == 0)
                UpdateSearchControls();
        }

        public SavenSaveFileViewerDraft CaptureDraft(string path, byte[] fingerprint)
            => SavenSaveFileViewerDraft.Capture(path, fingerprint, _expanded, _edits);

        public void RestoreExpansion(SavenSaveFileViewerDraft draft)
            => _expanded.UnionWith(draft.ExpandedPaths ?? Enumerable.Empty<string>());

        public bool TryRestoreEdits(SavenSaveFileViewerDraft draft, byte[] fingerprint)
            => draft.TryRestore(fingerprint, _root, _edits);

        public SavenSaveDataRow[] GetEdits() => _edits.ToArray();

        VisualElement MakeFieldHeader()
        {
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Stretch;
            header.Add(_collapseAll);
            var label = MakeLabel(2);
            label.text = "Field";
            header.Add(label);
            return header;
        }

        Button MakeCollapseAllButton()
        {
            var button = new Button(() =>
            {
                _expanded.Clear();
                _revealSearchMatch = false;
                RebuildVisibleRows();
            })
            {
                tooltip = "Collapse All"
            };
            button.style.width = 28;
            button.style.flexShrink = 0;
            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.Center;
            button.style.marginLeft = 0;
            button.style.marginRight = 0;
            button.style.marginTop = 0;
            button.style.marginBottom = 0;
            button.style.paddingLeft = 0;
            button.style.paddingRight = 0;
            button.style.paddingTop = 0;
            button.style.paddingBottom = 0;
            button.style.backgroundColor = Color.clear;
            button.style.backgroundImage = StyleKeyword.None;
            button.style.borderLeftWidth = 0;
            button.style.borderRightWidth = 0;
            button.style.borderTopWidth = 0;
            button.style.borderBottomWidth = 0;
            button.SetEnabled(false);

            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.style.width = 16;
            icon.style.height = 16;
            icon.generateVisualContent += context =>
            {
                var painter = context.painter2D;
                painter.strokeColor = button.resolvedStyle.color;
                painter.lineWidth = 1.5f;
                painter.BeginPath();
                painter.MoveTo(new Vector2(4, 2));
                painter.LineTo(new Vector2(8, 5.5f));
                painter.LineTo(new Vector2(12, 2));
                painter.MoveTo(new Vector2(3, 8));
                painter.LineTo(new Vector2(13, 8));
                painter.MoveTo(new Vector2(4, 14));
                painter.LineTo(new Vector2(8, 10.5f));
                painter.LineTo(new Vector2(12, 14));
                painter.Stroke();
            };
            button.Add(icon);
            return button;
        }

        static Label MakeLabel(int paddingLeft)
        {
            var label = new Label();
            label.style.marginLeft = 0;
            label.style.marginRight = 0;
            label.style.marginTop = 0;
            label.style.marginBottom = 0;
            label.style.paddingLeft = paddingLeft;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            return label;
        }

        static void DrawTreeGuides(VisualElement cell, MeshGenerationContext context)
        {
            if (cell.userData is not SavenSaveDataRow row || row.Depth <= 0)
                return;

            var painter = context.painter2D;
            painter.strokeColor = EditorGUIUtility.isProSkin
                ? new Color(1, 1, 1, 0.19f) : new Color(0, 0, 0, 0.23f);
            painter.lineWidth = 1;
            var depth = Math.Min(row.Depth, _maxVisualDepth);
            painter.BeginPath();
            for (var level = 0; level < depth; level++)
            {
                var x = _treePadding + _treeFolderOffset + level * _treeIndent;
                painter.MoveTo(new Vector2(x, 0));
                painter.LineTo(new Vector2(x, cell.layout.height));
            }
            painter.Stroke();
        }

        VisualElement MakeFieldCell()
        {
            var cell = new VisualElement();
            cell.style.flexDirection = FlexDirection.Row;
            cell.style.alignItems = Align.Center;
            cell.style.height = _rowHeight;
            cell.style.flexShrink = 0;
            cell.style.marginTop = 0;
            cell.style.marginBottom = 0;
            cell.style.paddingLeft = _treePadding;
            cell.generateVisualContent += context => DrawTreeGuides(cell, context);

            var toggle = new Button();
            toggle.style.width = _treeToggleWidth;
            toggle.style.height = 18;
            toggle.style.fontSize = 9.33f;
            toggle.style.flexShrink = 0;
            toggle.style.backgroundColor = Color.clear;
            toggle.style.backgroundImage = StyleKeyword.None;
            toggle.style.borderLeftWidth = 0;
            toggle.style.borderRightWidth = 0;
            toggle.style.borderTopWidth = 0;
            toggle.style.borderBottomWidth = 0;
            toggle.style.marginLeft = 0;
            toggle.style.marginRight = _treeToggleGap;
            toggle.style.paddingLeft = 0;
            toggle.style.paddingRight = 0;
            toggle.clickable.activators.Add(new ManipulatorActivationFilter
            {
                button = MouseButton.LeftMouse,
                modifiers = EventModifiers.Alt
            });
            toggle.clickable.clickedWithEventInfo += evt =>
            {
                if (cell.userData is not SavenSaveDataRow row)
                    return;

                var recursive = evt is IPointerEvent { altKey: true } || evt is IMouseEvent { altKey: true };
                var expand = !IsExpanded(row);
                if (!expand && SearchReveals(row))
                    _revealSearchMatch = false;

                if (recursive)
                    SetBranchExpansion(_expanded, row, expand);
                else if (expand)
                    _expanded.Add(row.Path);
                else
                    _expanded.Remove(row.Path);

                RebuildVisibleRows();
            };
            cell.Add(toggle);

            var folder = new Image { pickingMode = PickingMode.Ignore, scaleMode = ScaleMode.ScaleToFit };
            folder.style.width = 16;
            folder.style.height = 16;
            folder.style.marginRight = 4;
            folder.style.flexShrink = 0;
            cell.Add(folder);
            cell.Add(MakeLabel(0));
            var count = MakeLabel(6);
            count.style.opacity = 0.65f;
            count.style.flexShrink = 0;
            cell.Add(count);
            return cell;
        }

        void BindFieldCell(VisualElement element, int index)
        {
            var row = _rows[index];
            element.userData = row;
            var indent = _treePadding + Math.Min(row.Depth, _maxVisualDepth) * _treeIndent;
            element.style.paddingLeft = row.CanExpand ? indent : indent + _treeFolderOffset;
            element.MarkDirtyRepaint();

            var toggle = (Button)element[0];
            var folder = (Image)element[1];
            var label = (Label)element[2];
            var expanded = IsExpanded(row);
            folder.style.display = row.CanExpand ? DisplayStyle.Flex : DisplayStyle.None;
            folder.image = row.CanExpand
                ? EditorGUIUtility.IconContent(expanded ? "FolderOpened Icon" : "Folder Icon").image
                : null;
            toggle.style.display = row.CanExpand ? DisplayStyle.Flex : DisplayStyle.None;
            toggle.text = expanded ? "▼" : "▶";
            var shortcut = Application.platform == RuntimePlatform.OSXEditor ? "Option" : "Alt";
            toggle.tooltip = expanded ? $"Collapse ({shortcut}-click: collapse branch)"
                : $"Expand ({shortcut}-click: expand branch)";
            label.text = row.Name;
            label.style.unityFontStyleAndWeight = row.CanExpand ? FontStyle.Bold : FontStyle.Normal;
            label.tooltip = row.Path;
            HighlightSearchMatch(label, row, SearchColumn.Field);
            var count = (Label)element[3];
            count.style.display = row.CollectionCount.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
            count.text = row.CollectionCount is int size ? $"{size} items" : string.Empty;
        }

        static VisualElement MakeTypeCell()
        {
            var cell = new VisualElement();
            cell.style.height = _rowHeight;
            cell.style.paddingLeft = 8;
            cell.style.justifyContent = Justify.Center;
            cell.style.alignItems = Align.FlexStart;
            cell.style.overflow = Overflow.Hidden;

            var label = MakeLabel(0);
            label.style.opacity = 0.82f;
            cell.Add(label);
            return cell;
        }

        void BindTypeCell(VisualElement element, int index)
        {
            var row = _rows[index];
            var label = (Label)element[0];
            label.text = row.TypeName;
            HighlightSearchMatch(label, row, SearchColumn.Type);
        }

        public void RebuildVisibleRows()
        {
            if (_root == null && _searchDirty)
                RefreshSearchResults();

            _rows.Clear();
            if (_root != null)
                AddVisibleChildren(_root);

            _table.style.display = _root == null ? DisplayStyle.None : DisplayStyle.Flex;
            _table.RefreshItems();
            _collapseAll.SetEnabled(_expanded.Count != 0 || (_revealSearchMatch && CurrentSearchPath != null));
            ScrollToSearchMatch();
        }

        bool IsExpanded(SavenSaveDataRow row) => _expanded.Contains(row.Path) || SearchReveals(row);

        static void SetBranchExpansion(HashSet<string> expandedPaths, SavenSaveDataRow row, bool expand)
        {
            if (!expand)
            {
                expandedPaths.RemoveWhere(path => path == row.Path ||
                    (path.Length > row.Path.Length && path.StartsWith(row.Path, StringComparison.Ordinal) &&
                     path[row.Path.Length] is '.' or '['));
                return;
            }

            if (!row.CanExpand)
                return;

            expandedPaths.Add(row.Path);
            foreach (var child in row.GetChildren())
                SetBranchExpansion(expandedPaths, child, true);
        }

        void AddVisibleChildren(SavenSaveDataRow parent)
        {
            foreach (var row in parent.GetChildren())
            {
                _rows.Add(row);
                if (row.CanExpand && IsExpanded(row))
                    AddVisibleChildren(row);
            }
        }

        VisualElement MakeValueCell()
        {
            var cell = new VisualElement();
            cell.style.height = _rowHeight;
            cell.style.flexShrink = 0;
            cell.style.justifyContent = Justify.Center;

            var input = new TextField();
            input.style.marginTop = 1;
            input.style.marginBottom = 1;
            input.RegisterValueChangedCallback(change => UpdateEditedValue(cell, change.newValue));
            cell.Add(input);

            var enumPicker = new PopupField<string>();
            enumPicker.style.marginTop = 1;
            enumPicker.style.marginBottom = 1;
            enumPicker.RegisterValueChangedCallback(change => UpdateEditedValue(cell, change.newValue));
            cell.Add(enumPicker);

            var checkbox = new Toggle();
            checkbox.style.marginLeft = 8;
            checkbox.style.alignSelf = Align.FlexStart;
            checkbox.RegisterValueChangedCallback(change => UpdateEditedValue(cell, change.newValue.ToString()));
            cell.Add(checkbox);
            cell.Add(new VisualElement());

            var summary = MakeLabel(0);
            summary.style.marginLeft = 8;
            summary.style.alignSelf = Align.FlexStart;
            cell.Add(summary);

            var edit = new Button(() =>
            {
                if (!_editingAllowed || _editModeEnabled ||
                    cell.userData is not SavenSaveDataRow { Editable: true } row)
                    return;

                _inlineEditRow = row;
                BindValueCell(cell, _rows.IndexOf(row));
                var editor = cell.Children().Take(4).First(child => child.style.display.value != DisplayStyle.None);
                (editor == cell[3] ? editor[0] : editor).Focus();
            })
            {
                tooltip = "Click to enable Edit Mode"
            };
            edit.style.position = Position.Absolute;
            edit.style.left = 0;
            edit.style.right = 0;
            edit.style.top = 0;
            edit.style.bottom = 0;
            edit.style.marginLeft = 0;
            edit.style.marginRight = 0;
            edit.style.marginTop = 0;
            edit.style.marginBottom = 0;
            edit.style.backgroundColor = Color.clear;
            edit.style.borderLeftWidth = 0;
            edit.style.borderRightWidth = 0;
            edit.style.borderTopWidth = 0;
            edit.style.borderBottomWidth = 0;

            edit.RegisterCallback<PointerEnterEvent>(_ => ShowHoverPencil());
            edit.RegisterCallback<PointerMoveEvent>(_ => ShowHoverPencil());
            edit.RegisterCallback<PointerLeaveEvent>(_ => HideHoverPencil(cell));
            edit.RegisterCallback<FocusInEvent>(_ => ShowHoverPencil());
            edit.RegisterCallback<FocusOutEvent>(_ => HideHoverPencil(cell));
            edit.RegisterCallback<DetachFromPanelEvent>(_ => HideHoverPencil(cell));
            cell.RegisterCallback<FocusOutEvent>(evt =>
            {
                if (cell.userData is not SavenSaveDataRow row || !ReferenceEquals(row, _inlineEditRow) ||
                    evt.relatedTarget is VisualElement next && (next == cell || cell.Contains(next)))
                    return;

                cell.schedule.Execute(() =>
                {
                    if (!ReferenceEquals(row, cell.userData))
                        return;

                    if (ReferenceEquals(row, _inlineEditRow))
                    {
                        if (cell.focusController?.focusedElement is VisualElement focused && cell.Contains(focused))
                            return;
                        _inlineEditRow = null;
                    }
                    BindValueCell(cell, _rows.IndexOf(row));
                });
            });
            cell.Add(edit);
            return cell;

            void ShowHoverPencil()
            {
                if (edit.style.display.value == DisplayStyle.None)
                    return;

                var position = _host.WorldToLocal(cell.worldBound.position);
                _hoverPencil.style.left = position.x - 24;
                _hoverPencil.style.top = position.y;
                _hoverPencil.userData = cell;
                _hoverPencil.style.display = DisplayStyle.Flex;
            }
        }

        void HideHoverPencil(VisualElement cell)
        {
            if (_hoverPencil?.userData != cell)
                return;

            _hoverPencil.style.display = DisplayStyle.None;
            _hoverPencil.userData = null;
        }

        void UpdateEditedValue(VisualElement cell, string value)
        {
            if (!_editingAllowed ||
                cell.userData is not SavenSaveDataRow { Editable: true } row ||
                (!_editModeEnabled && !ReferenceEquals(row, _inlineEditRow)))
                return;

            if (row.Text != value)
            {
                row.Text = value;
                _searchDirty = true;
                if (_searchQuery.Length != 0 && _searchMatches.Count == 0)
                    UpdateSearchControls();
            }

            if (row.Changed)
                _edits.Add(row);
            else
                _edits.Remove(row);
            if (!_editModeEnabled)
                _hasInlineEdits = _edits.Count != 0;

            EditsChanged?.Invoke();
        }

        void BindValueCell(VisualElement element, int index)
        {
            var row = _rows[index];
            element.userData = null;

            var input = (TextField)element[0];
            var enumPicker = (PopupField<string>)element[1];
            var checkbox = (Toggle)element[2];
            var numberSlot = element[3];
            var summary = (Label)element[4];
            var canEnableEditing = _editingAllowed && row.Editable;
            var canEdit = canEnableEditing && (_editModeEnabled || ReferenceEquals(row, _inlineEditRow));
            var showEditShortcut = canEnableEditing && !canEdit;
            element[5].style.display = showEditShortcut ? DisplayStyle.Flex : DisplayStyle.None;
            HideHoverPencil(element);
            var showPicker = row.IsEnum;
            var showCheckbox = row.IsBoolean;
            var readOnlyTooltip = canEnableEditing
                ? "Click to edit this value." : "This value is read-only.";
            var showNumber = canEdit && !showPicker && !showCheckbox && BindNumberCell(element, numberSlot, row);
            input.style.display = canEdit && !showPicker && !showCheckbox && !showNumber
                ? DisplayStyle.Flex : DisplayStyle.None;
            numberSlot.style.display = showNumber ? DisplayStyle.Flex : DisplayStyle.None;
            enumPicker.style.display = showPicker ? DisplayStyle.Flex : DisplayStyle.None;
            checkbox.style.display = showCheckbox ? DisplayStyle.Flex : DisplayStyle.None;
            summary.style.display = !canEdit && !showPicker && !showCheckbox
                ? DisplayStyle.Flex : DisplayStyle.None;

            if (showPicker)
            {
                var choices = new List<string>(row.GetEnumNames());
                // An older save may contain a value that the current enum no longer names.
                if (!choices.Contains(row.Text))
                    choices.Insert(0, row.Text);
                enumPicker.choices = choices;
                enumPicker.SetValueWithoutNotify(row.Text);
                enumPicker.SetEnabled(canEdit);
                enumPicker.tooltip = canEdit ? row.Path : readOnlyTooltip;
                HighlightSearchMatch(enumPicker.Q<TextElement>(className: PopupField<string>.textUssClassName),
                    row, SearchColumn.Value, tintBackground: false);
            }
            else if (showCheckbox)
            {
                checkbox.SetValueWithoutNotify(bool.Parse(row.Text));
                checkbox.SetEnabled(canEdit);
                checkbox.tooltip = canEdit ? row.Path : readOnlyTooltip;
                HighlightSearchMatch(checkbox.Q(className: Toggle.checkmarkUssClassName), row, SearchColumn.Value);
            }
            else if (canEdit && !showNumber)
            {
                input.SetValueWithoutNotify(row.Text);
                HighlightSearchMatch(input.Q<TextElement>(), row, SearchColumn.Value, tintBackground: false);
            }
            else if (!canEdit)
            {
                summary.text = row.Text;
                summary.tooltip = row.CanExpand ? null : readOnlyTooltip;
                HighlightSearchMatch(summary, row, SearchColumn.Value);
            }
            element.userData = row;
        }

        bool BindNumberCell(VisualElement cell, VisualElement slot, SavenSaveDataRow row)
        {
            switch (row.FieldTypeCode)
            {
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                    BindNumberField(cell, slot, static () => new IntegerField(), row);
                    break;
                case TypeCode.UInt32:
                    BindNumberField(cell, slot, static () => new UnsignedIntegerField(), row);
                    break;
                case TypeCode.Int64:
                    BindNumberField(cell, slot, static () => new LongField(), row);
                    break;
                case TypeCode.UInt64:
                    BindNumberField(cell, slot, static () => new UnsignedLongField(), row);
                    break;
                case TypeCode.Single:
                    BindNumberField(cell, slot, static () => new FloatField { formatString = "R" }, row);
                    break;
                case TypeCode.Double:
                    BindNumberField(cell, slot, static () => new DoubleField { formatString = "R" }, row);
                    break;
                default:
                    return false;
            }
            return true;
        }

        void BindNumberField<T>(VisualElement cell, VisualElement slot, Func<BaseField<T>> makeField, SavenSaveDataRow row)
        {
            if (slot.childCount == 0 || slot[0] is not BaseField<T> field)
            {
                slot.Clear();
                field = makeField();
                field.style.marginTop = 1;
                field.style.marginBottom = 1;
                field.RegisterValueChangedCallback(change => UpdateEditedValue(cell, SavenSaveDataRow.FormatValue(change.newValue)));
                slot.Add(field);
            }

            // Byte and short rows use IntegerField so pending out-of-range edits can still
            // be shown after scrolling. The row's original type is checked when saving.
            var value = (T)Convert.ChangeType(row.Text, typeof(T), CultureInfo.InvariantCulture);
            field.SetValueWithoutNotify(value);
            HighlightSearchMatch(field.Q<TextElement>(), row, SearchColumn.Value, tintBackground: false);
        }
    }
}
