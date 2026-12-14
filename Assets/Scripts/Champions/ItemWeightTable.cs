using System.Collections.Generic;
using UnityEngine;

namespace DM.Champions
{
  // Item weights for the running game, read from the item table JSON
  // (DungeonMasterItems-with-slot-rules.json). Same name handling as the editor.
  public sealed class ItemWeightTable
  {
    [System.Serializable]
    private sealed class Row
    {
      public string name = null;
      public string spriteKey = null;
      public string[] variants = null;
      public float weight = 0f;
    }

    [System.Serializable]
    private sealed class Table { public Row[] items = null; }

    private readonly Dictionary<string, int> tenths =
        new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);

    public ItemWeightTable(TextAsset json)
    {
      Table table = json != null ? JsonUtility.FromJson<Table>(json.text) : null;
      if (table == null || table.items == null)
      {
        Debug.LogError("ItemWeightTable: item table is missing or unreadable.");
        return;
      }
      foreach (Row row in table.items)
      {
        int weight = ChampionRules.WeightTenths(row.weight);
        tenths.TryAdd(ItemSlotRules.NormalizeChampionAssetKey(row.name), weight);
        tenths.TryAdd(ItemSlotRules.NormalizeChampionAssetKey(row.spriteKey), weight);
        if (row.variants != null)
          foreach (string variant in row.variants)
            tenths.TryAdd(ItemSlotRules.NormalizeChampionAssetKey(variant), weight);
      }
    }

    public int WeightTenths(string name)
    {
      string key = ItemSlotRules.NormalizeChampionAssetKey(name);
      // A torch is listed by state; a filled potion weighs its flask.
      if (key == "TORCH") key = "TORCHUNLIT";
      else if (key == "VENPOTION") key = "EMPTYFLASK";
      return tenths.TryGetValue(key, out int weight) ? weight : 0;
    }
  }
}
