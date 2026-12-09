using System;
using System.Linq;
using NUnit.Framework;
using Saven.Editor;
using UnityEngine.UIElements;

namespace Saven.Tests
{
    public sealed class SavenSaveFileViewerFieldSearchTests
    {
        [Test]
        public void PathSearchRevealsCollapsedFieldsAndClearingRestoresExpansion()
        {
            var table = CreateTable(new Model());

            table.SetSearchQuery("  PLAYER.Inventory[1].COUNT  ");

            Assert.That(VisiblePaths(table), Is.EqualTo(new[]
            {
                "player", "player.inventory", "player.inventory[0]", "player.inventory[1]",
                "player.inventory[1].count", "world"
            }));
            Assert.That(Position(table), Is.EqualTo("1 / 1"));
            Assert.That(table.CaptureDraft("save.dat", new byte[] { 1 }).ExpandedPaths, Is.Empty);

            table.SetSearchQuery(string.Empty);

            Assert.That(VisiblePaths(table), Is.EqualTo(new[] { "player", "world" }));
            Assert.That(Position(table), Is.Empty);
        }

        [Test]
        public void NavigationRevealsTheNextBranchAndWraps()
        {
            var table = CreateTable(new Model());
            table.SetSearchQuery("count");
            Assert.That(Position(table), Is.EqualTo("1 / 3"));
            Assert.That(VisiblePaths(table), Does.Contain("player.inventory[0].count"));

            table.MoveToSearchMatch(1);
            Assert.That(Position(table), Is.EqualTo("2 / 3"));
            Assert.That(VisiblePaths(table), Does.Contain("player.inventory[1].count"));

            table.MoveToSearchMatch(1);
            Assert.That(Position(table), Is.EqualTo("3 / 3"));
            Assert.That(VisiblePaths(table), Does.Contain("world.count"));
            Assert.That(VisiblePaths(table), Does.Not.Contain("player.inventory[1].count"));

            table.MoveToSearchMatch(1);
            Assert.That(Position(table), Is.EqualTo("1 / 3"));
            table.MoveToSearchMatch(-1);
            Assert.That(Position(table), Is.EqualTo("3 / 3"));
        }

        [Test]
        public void LivePreviewPreservesTheMatchAndFindsNewPathsOnNavigation()
        {
            var table = CreateTable(new Model());
            table.SetSearchQuery("count");
            table.MoveToSearchMatch(1);

            var live = new Model();
            live.player.inventory = new[] { new Item(), new Item(), new Item() };
            table.SetRoot(MakeRoot(live), refreshSearch: false);
            table.RebuildVisibleRows();

            Assert.That(VisiblePaths(table), Does.Contain("player.inventory[1].count"));
            table.MoveToSearchMatch(1);
            Assert.That(Position(table), Is.EqualTo("3 / 4"));
            Assert.That(VisiblePaths(table), Does.Contain("player.inventory[2].count"));
        }

        [Test]
        public void LivePreviewDoesNotRescanWhenTheCurrentPathDisappears()
        {
            var table = CreateTable(new Model());
            table.SetSearchQuery("inventory[1].count");
            var live = new Model();
            live.player.inventory = new[] { new Item() };

            table.SetRoot(MakeRoot(live), refreshSearch: false);
            table.RebuildVisibleRows();

            Assert.That(Position(table), Is.EqualTo("1 / 1"));
            Assert.That(VisiblePaths(table), Does.Not.Contain("player.inventory[1].count"));

            table.MoveToSearchMatch(1);

            Assert.That(Position(table), Is.EqualTo("0 matches"));
            Assert.That(VisiblePaths(table), Is.EqualTo(new[] { "player", "world" }));
        }

        [Test]
        public void MatchingFieldLabelIsHighlightedAndClearsWhenItsCellIsReused()
        {
            var table = CreateTable(new Model());
            var fields = ((MultiColumnListView)table.View).columns[0];
            var cell = fields.makeCell();
            var label = (Label)cell[2];

            table.SetSearchQuery("world.count");
            fields.bindCell(cell, Array.IndexOf(VisiblePaths(table), "world.count"));
            Assert.That(label.text, Is.EqualTo("count"));
            Assert.That(label.style.backgroundColor.keyword, Is.Not.EqualTo(StyleKeyword.Null));

            table.SetSearchQuery(string.Empty);
            fields.bindCell(cell, 0);
            Assert.That(label.text, Is.EqualTo("player"));
            Assert.That(label.style.backgroundColor.keyword, Is.EqualTo(StyleKeyword.Null));
        }

        [TestCase("message", true, false, false)]
        [TestCase("string", false, true, true)]
        [TestCase("value", false, false, true)]
        public void OnlyMatchingColumnsAreHighlightedAndTheRowCountsOnce(string query, bool field, bool type, bool value)
        {
            var table = new SavenSaveFileViewerTable(new VisualElement());
            table.SetRoot(SavenSaveDataRow.CreateRoot(typeof(TextModel), new TextModel(), usesUnityJson: true));

            table.SetSearchQuery(query);

            Assert.That(Position(table), Is.EqualTo("1 / 1"));
            Assert.That(IsHighlighted(table, 0, "message"), Is.EqualTo(field));
            Assert.That(IsHighlighted(table, 1, "message"), Is.EqualTo(type));
            Assert.That(IsHighlighted(table, 2, "message"), Is.EqualTo(value));
        }

        [Test]
        public void LiveValueMatchesStayCachedUntilNavigation()
        {
            var model = new Model();
            model.world.count = 42;
            var table = CreateTable(model);
            table.SetSearchQuery("42");
            Assert.That(IsHighlighted(table, 2, "world.count"), Is.True);

            var live = new Model();
            live.player.inventory[1].count = 42;
            table.SetRoot(MakeRoot(live), refreshSearch: false);
            table.RebuildVisibleRows();

            Assert.That(Position(table), Is.EqualTo("1 / 1"));
            Assert.That(IsHighlighted(table, 2, "world.count"), Is.True);
            Assert.That(VisiblePaths(table), Does.Not.Contain("player.inventory[1].count"));

            table.MoveToSearchMatch(1);
            Assert.That(VisiblePaths(table), Does.Contain("player.inventory[1].count"));
            Assert.That(IsHighlighted(table, 2, "player.inventory[1].count"), Is.True);
        }

        static bool IsHighlighted(SavenSaveFileViewerTable table, int columnIndex, string path)
        {
            var column = ((MultiColumnListView)table.View).columns[columnIndex];
            var cell = column.makeCell();
            column.bindCell(cell, Array.IndexOf(VisiblePaths(table), path));
            Assert.That(cell.style.backgroundColor.keyword, Is.EqualTo(StyleKeyword.Null));
            var target = columnIndex switch { 0 => cell[2], 1 => cell[0], _ => cell[4] };
            return target.style.backgroundColor.keyword != StyleKeyword.Null;
        }

        static SavenSaveFileViewerTable CreateTable(Model model)
        {
            var table = new SavenSaveFileViewerTable(new VisualElement());
            table.SetRoot(MakeRoot(model));
            table.RebuildVisibleRows();
            return table;
        }

        static SavenSaveDataRow MakeRoot(Model model) => SavenSaveDataRow.CreateRoot(typeof(Model), model, usesUnityJson: true);

        static string[] VisiblePaths(SavenSaveFileViewerTable table)
            => ((MultiColumnListView)table.View).itemsSource.Cast<SavenSaveDataRow>().Select(row => row.Path).ToArray();

        static string Position(SavenSaveFileViewerTable table) => table.SearchBar.Q<Label>("field-search-position").text;

        [Serializable]
        sealed class TextModel
        {
            public string message = "string value";
        }

        [Serializable]
        sealed class Model
        {
            public Player player = new();
            public Item world = new();
        }

        [Serializable]
        sealed class Player
        {
            public Item[] inventory = { new(), new() };
        }

        [Serializable]
        sealed class Item
        {
            public int count = 1;
        }
    }
}
