[assembly: global::Sv.Columns.Entities.ColumnsHudSchemaAttribute("sv-columns-hud-1:3:6:Health9:MaxHealth6:Shield1:6:Health9:MaxHealth2:4:Dead9:LowHealth1:4:hand8:HandSlot1:8:backpack5:Owner", typeof(global::Sv.Columns.Entities.HudTests.Glue.Hud), typeof(global::Sv.Columns.Entities.HudTests.Glue.WeaveHud), typeof(global::Sv.Columns.Entities.HudTests.Glue.BackpackRow))]
[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudSystem<global::Sv.Columns.Entities.HudTests.Glue.Hud>))]
[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudSystem<global::Sv.Columns.Entities.HudTests.Glue.WeaveHud>))]
[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudRowsSystem<global::Sv.Columns.Entities.HudTests.Glue.BackpackRow>))]

namespace Sv.Columns.Entities.HudTests.Glue
{
    [global::Unity.Properties.GeneratePropertyBag]
    public partial struct Hud : global::Unity.Entities.IComponentData, global::Sv.Columns.Entities.IColumnsHud
    {
        public int Health;
        public int MaxHealth;
        public int Shield;
        public float Health_Percent;
        public bool Dead;
        public bool LowHealth;

        public string Lanes => "Health,MaxHealth,Shield";

        public string Events => "Dead,LowHealth";

        public string Anchors => "";

        public void Read(in global::Sv.Columns.ColumnView view, int slot, in global::Unity.Collections.FixedList128Bytes<int> lanes, in global::Unity.Collections.FixedList64Bytes<int> events, in global::Unity.Collections.FixedList32Bytes<int> anchors)
        {
            var lane0 = view.Get(slot, lanes[0]);
            var lane1 = view.Get(slot, lanes[1]);
            var lane2 = view.Get(slot, lanes[2]);
            Health = lane0;
            MaxHealth = lane1;
            Shield = lane2;
            Health_Percent = lane1 == 0 ? 0f : (float)lane0 / lane1;
            Dead = view.Event(slot, events[0]);
            LowHealth = view.Event(slot, events[1]);
        }
    }

    [global::Unity.Properties.GeneratePropertyBag]
    public partial struct WeaveHud : global::Unity.Entities.IComponentData, global::Sv.Columns.Entities.IColumnsHud
    {
        public Hud Self;
        public Hud Hand;
        public bool HasHand;

        public string Lanes => default(Hud).Lanes;

        public string Events => default(Hud).Events;

        public string Anchors => "HandSlot";

        public void Read(in global::Sv.Columns.ColumnView view, int slot, in global::Unity.Collections.FixedList128Bytes<int> lanes, in global::Unity.Collections.FixedList64Bytes<int> events, in global::Unity.Collections.FixedList32Bytes<int> anchors)
        {
            Self.Read(view, slot, lanes, events, anchors);
            var at0 = view.Get(slot, anchors[0]) - 1;
            HasHand = view.IsAlive(at0);
            Hand = default;
            if (HasHand) Hand.Read(view, at0, lanes, events, anchors);
        }
    }

    [global::Unity.Properties.GeneratePropertyBag]
    public partial struct BackpackRow : global::Unity.Entities.IBufferElementData, global::Sv.Columns.Entities.IColumnsHudRow
    {
        public Hud Item;
        public int Slot;

        public string Lanes => default(Hud).Lanes;

        public string Events => default(Hud).Events;

        public string Owner => "Owner";

        public void Read(in global::Sv.Columns.ColumnView view, int slot, in global::Unity.Collections.FixedList128Bytes<int> lanes, in global::Unity.Collections.FixedList64Bytes<int> events)
        {
            Slot = slot;
            Item = default;
            Item.Read(view, slot, lanes, events, default(global::Unity.Collections.FixedList32Bytes<int>));
        }
    }
}
