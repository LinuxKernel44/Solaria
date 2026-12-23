using System;

namespace Solaria
{
    public enum Tool { Shovel, Axe, Pickaxe }

    [Serializable]
    public class Inventory
    {
        public float dirt;                  // m³
        public int stone, wood, crystal, fruit;
        public int[] tool = new int[3];     // niveau de chaque outil : 0, 1, 2

        public static readonly string[][] ToolNames =
        {
            new[] { "Pelle en bois", "Pelle renforcée", "Pelle de cristal" },
            new[] { "Hache en bois", "Hache renforcée", "Hache de cristal" },
            new[] { "Pioche en bois", "Pioche renforcée", "Pioche de cristal" },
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
