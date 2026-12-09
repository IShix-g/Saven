using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Editor
{
    sealed partial class SavenSaveFileViewerTable
    {
        [Flags]
        enum SearchColumn
        {
            None = 0,
            Field = 1,
            Type = 2,
            Value = 4
        }

        readonly List<string> _searchMatches = new();
        readonly Dictionary<string, SearchColumn> _matchedColumns = new(StringComparer.Ordinal);
        string _searchQuery = string.Empty;
        int _searchIndex = -1;
        bool _searchDirty;
        bool _revealSearchMatch;
        bool _scrollToSearchMatch;
        ToolbarSearchField _searchField;
        Label _searchPosition;
        Button _previousMatch;
        Button _nextMatch;

        string CurrentSearchPath => _searchIndex >= 0 ? _searchMatches[_searchIndex] : null;

        VisualElement MakeSearchBar()
        {
            var bar = new Toolbar();
            bar.style.justifyContent = Justify.FlexEnd;
            _searchField = new ToolbarSearchField { tooltip = "Search field names, paths, types, and values" };
            _searchField.style.flexGrow = 1;
            _searchField.style.minWidth = 0;
            _searchField.style.maxWidth = 300;
            if (_searchField.Q<TextField>() is { } textField)
                textField.textEdition.placeholder = "Search fields, types, and values";
            _searchField.RegisterValueChangedCallback(change => SetSearchQuery(change.newValue));
            _searchField.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter)
                    return;

                if (_searchQuery.Length == 0)
                    return;

                MoveToSearchMatch(evt.shiftKey ? -1 : 1);
                evt.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            bar.Add(_searchField);

            _searchPosition = new Label { name = "field-search-position" };
            _searchPosition.style.marginLeft = 6;
            _searchPosition.style.marginRight = 6;
            _searchPosition.style.flexShrink = 0;
            _searchPosition.style.unityTextAlign = TextAnchor.MiddleCenter;
            bar.Add(_searchPosition);
            _previousMatch = new ToolbarButton(() => MoveToSearchMatch(-1)) { text = "↑", tooltip = "Previous match (Shift+Enter)" };
            _nextMatch = new ToolbarButton(() => MoveToSearchMatch(1)) { text = "↓", tooltip = "Next match (Enter)" };
            _previousMatch.style.flexShrink = _nextMatch.style.flexShrink = 0;
            bar.Add(_previousMatch);
            bar.Add(_nextMatch);
            UpdateSearchControls();
            return bar;
        }

        internal void SetSearchQuery(string query)
        {
            query = query?.Trim() ?? string.Empty;
            if (query == _searchQuery)
                return;

            _searchQuery = query;
            _searchIndex = -1;
            _revealSearchMatch = query.Length != 0;
            RefreshSearchResults();
            RebuildVisibleRows();
        }

        void RefreshSearchResults()
        {
            if (_searchQuery.Length == 0 && _searchMatches.Count == 0)
            {
                _searchDirty = false;
                UpdateSearchControls();
                return;
            }

            var previousPath = CurrentSearchPath;
            _searchMatches.Clear();
            _matchedColumns.Clear();
            if (_root != null && _searchQuery.Length != 0)
                FindMatches(_root);

            var previousIndex = previousPath == null ? -1 : _searchMatches.IndexOf(previousPath);
            _searchIndex = previousIndex >= 0 ? previousIndex : _searchMatches.Count == 0 ? -1 : 0;
            _searchDirty = false;
            _scrollToSearchMatch = _revealSearchMatch && _searchIndex >= 0;
            UpdateSearchControls();
        }

        void FindMatches(SavenSaveDataRow parent)
        {
            foreach (var row in parent.GetChildren())
            {
                var columns = SearchColumn.None;
                if (ContainsQuery(row.Path))
                    columns |= SearchColumn.Field;
                if (ContainsQuery(row.TypeName))
                    columns |= SearchColumn.Type;
                if (ContainsQuery(row.Text))
                    columns |= SearchColumn.Value;
                if (columns != SearchColumn.None)
                {
                    _searchMatches.Add(row.Path);
                    _matchedColumns[row.Path] = columns;
                }

                if (row.CanExpand)
                    FindMatches(row);
            }
        }

        bool ContainsQuery(string text) => text.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0;

        bool SearchReveals(SavenSaveDataRow row)
        {
            var path = CurrentSearchPath;
            return _revealSearchMatch && path != null && path.Length > row.Path.Length &&
                path.StartsWith(row.Path, StringComparison.Ordinal) && path[row.Path.Length] is '.' or '[';
        }

        internal void MoveToSearchMatch(int direction)
        {
            var previousPath = CurrentSearchPath;
            if (_searchDirty)
                RefreshSearchResults();

            if (_searchMatches.Count != 0)
            {
                if (CurrentSearchPath == previousPath)
                    _searchIndex = (_searchIndex + direction + _searchMatches.Count) % _searchMatches.Count;
                else if (direction < 0)
                    _searchIndex = _searchMatches.Count - 1;

                _revealSearchMatch = true;
                _scrollToSearchMatch = true;
            }

            UpdateSearchControls();
            RebuildVisibleRows();
        }

        void UpdateSearchControls()
        {
            _searchPosition.text = _searchQuery.Length == 0 ? string.Empty
                : _searchMatches.Count == 0 ? "0 matches" : $"{_searchIndex + 1} / {_searchMatches.Count}";
            var canNavigate = _searchMatches.Count != 0 || (_root != null && _searchDirty && _searchQuery.Length != 0);
            _previousMatch.SetEnabled(canNavigate);
            _nextMatch.SetEnabled(canNavigate);
        }

        void HighlightSearchMatch(VisualElement element, SavenSaveDataRow row, SearchColumn column, bool tintBackground = true)
        {
            if (element == null)
                return;

            if (!_matchedColumns.TryGetValue(row.Path, out var columns) || (columns & column) == 0)
            {
                element.style.backgroundColor = StyleKeyword.Null;
                element.style.color = StyleKeyword.Null;
                return;
            }

            var current = row.Path == CurrentSearchPath;
            if (EditorGUIUtility.isProSkin)
            {
                if (tintBackground)
                    element.style.backgroundColor = current ? new Color(.35f, .28f, .12f) : new Color(.25f, .22f, .15f);
                element.style.color = current ? new Color(1f, .90f, .61f) : new Color(.94f, .81f, .54f);
            }
            else
            {
                if (tintBackground)
                    element.style.backgroundColor = current ? new Color(1f, .83f, .49f) : new Color(.98f, .89f, .68f);
                element.style.color = new Color(.32f, .21f, .05f);
            }
        }

        int SearchRowIndex() => _rows.FindIndex(row => row.Path == CurrentSearchPath);

        void ScrollToSearchMatch()
        {
            if (!_scrollToSearchMatch)
                return;

            _scrollToSearchMatch = false;
            var path = CurrentSearchPath;
            _table.schedule.Execute(() =>
            {
                if (!_revealSearchMatch || CurrentSearchPath != path)
                    return;

                var index = SearchRowIndex();
                if (index >= 0)
                    _table.ScrollToItem(index);
            });
        }
    }
}
