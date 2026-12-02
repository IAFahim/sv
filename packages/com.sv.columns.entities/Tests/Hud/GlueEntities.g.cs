[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudSystem<global::Sv.Columns.Entities.HudTests.Glue.Hud>))]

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

        public void Read(in global::Sv.Columns.ColumnView view, int slot, in global::Unity.Collections.FixedList128Bytes<int> lanes, in global::Unity.Collections.FixedList64Bytes<int> events)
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
}
