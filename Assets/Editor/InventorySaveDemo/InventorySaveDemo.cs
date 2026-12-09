using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using UnityEditor;

namespace Saven.Demo
{
    [Serializable]
    sealed class InventorySaveDemo
    {
        internal const string FileName = "inventory-demo.dat";

        public PlayerData player;
        public WorldData world = new WorldData();

        [Serializable]
        public sealed class WorldData
        {
            public string area = "Forest";
            public int day = 1;
            public bool visited = true;
            public Weather weather = Weather.Sunny;
            public NumericExamples numbers = new NumericExamples();
            public List<string> landmarks;
            public Guid worldId = new Guid("7c9e6679-7425-40de-944b-e07fc1f90ae7");
            public DateTime discoveredAtUtc = new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc);
            public DateTimeOffset localVisitTime = new DateTimeOffset(2026, 12, 3, 9, 30, 0, TimeSpan.FromHours(9));
            public TimeSpan explorationTime = TimeSpan.FromMinutes(15);
            public Dictionary<string, int> regionVisits = new Dictionary<string, int> { ["Forest"] = 1 };
        }

        public enum Weather
        {
            Sunny,
            Rain,
            Snow
        }

        [Serializable]
        public sealed class NumericExamples
        {
            public sbyte sbyteValue = -8;
            public byte byteValue = 8;
            public short shortValue = -120;
            public ushort ushortValue = 120;
            public int intValue = -200;
            public uint uintValue = 200;
            public long longValue = -3_000_000_000;
            public ulong ulongValue = 3_000_000_000;
            public float floatValue = 2.5f;
            public double doubleValue = 0.125;
            public decimal decimalValue = 19.95m;
        }

        [OnDeserialized]
        void InitializeLegacyWorld(StreamingContext context)
        {
            world ??= new WorldData();
            world.landmarks ??= CreateLandmarks();
        }

        static List<string> CreateLandmarks() => new List<string> { "River", "Old Bridge" };

        [Serializable]
        public sealed class PlayerData
        {
            public string name;
            public List<ItemStack> inventory;
            public StorageStack[] storage;
        }

        [Serializable]
        public struct ItemStack
        {
            public string itemId;
            public int count;
        }

        [Serializable]
        public struct StorageStack
        {
            public string itemId;
            public int count;
            public double unitWeight;
        }

        [MenuItem("Window/Saven/Create Inventory Demo Save")]
        static void CreateSave()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            try
            {
                var settings = SavenSettings.LoadFromResources();
                if (settings == null)
                    throw new InvalidOperationException("Create Saven Settings before creating the demo save.");

                var store = settings.CreateSaveStore(FileName);
                var exists = File.Exists(store.FilePath);
                if (exists)
                    store.TryLoad<InventorySaveDemo>(out _, out _);
                else
                    store.Save(CreateModel());

                var result = exists ? "The demo save already exists." : "Created the demo save.";
                EditorUtility.DisplayDialog("Inventory Demo Save",
                    $"{result}\n\n{store.FilePath}\n\n" +
                    $"Open Window > Saven > Save File Viewer and select {Path.GetFileName(store.FilePath)}.", "OK");
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("Inventory Demo Save", error.Message, "OK");
            }
        }

        [MenuItem("Window/Saven/Create Inventory Demo Save", true)]
        static bool CanCreateSave() => !EditorApplication.isPlayingOrWillChangePlaymode;

        internal static InventorySaveDemo CreateModel()
        {
            return new InventorySaveDemo
            {
                world = new WorldData { landmarks = CreateLandmarks() },
                player = new PlayerData
                {
                    name = "Demo Player",
                    inventory = new List<ItemStack>
                    {
                        new ItemStack { itemId = "potion", count = 3 },
                        new ItemStack { itemId = "ether", count = 2 },
                        new ItemStack { itemId = "antidote", count = 5 }
                    },
                    storage = new[]
                    {
                        new StorageStack { itemId = "iron_ore", count = 12, unitWeight = 2.5 },
                        new StorageStack { itemId = "wood", count = 8, unitWeight = 0.75 }
                    }
                }
            };
        }
    }
}
