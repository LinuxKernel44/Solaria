using System;

namespace Solaria
{
    public enum Tool { Shovel, Axe, Pickaxe }

    [Serializable]
    public class Inventory
    {
        public float dirt;                  // m³
        public int stone, wood, crystal, fruit;
        public int[] tool = new int[3];     // level of each tool: 0, 1, 2

        public static readonly string[][] ToolNames =
        {
            new[] { "Wooden shovel", "Reinforced shovel", "Crystal shovel" },
            new[] { "Wooden axe", "Reinforced axe", "Crystal axe" },
            new[] { "Wooden pickaxe", "Reinforced pickaxe", "Crystal pickaxe" },
        };

        public struct Cost { public int wood, stone, crystal; }

        public static Cost CostOf(int level) =>
            level == 1 ? new Cost { wood = 8, stone = 10 } : new Cost { wood = 12, stone = 30, crystal = 5 };

        public bool CanCraft(Tool t)
        {
            int next = tool[(int)t] + 1;
            if (next > 2) return false;
            var c = CostOf(next);
            return wood >= c.wood && stone >= c.stone && crystal >= c.crystal;
        }

        public bool Craft(Tool t)
        {
            if (!CanCraft(t)) return false;
            var c = CostOf(tool[(int)t] + 1);
            wood -= c.wood;
            stone -= c.stone;
            crystal -= c.crystal;
            tool[(int)t]++;
            return true;
        }
    }
}
