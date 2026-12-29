using Studio.Authoring;

namespace Sv.Columns.Entities.Studio
{
    public sealed class ColumnsWorldExport : IJsonExport
    {
        public string Id => "com.sv.columns.entities";

        public string DisplayName => "sv Columns pack and starting entities";

        public bool CanExport => ColumnsJsonExport.CanExport;

        public void Write(string directory) => ColumnsJsonExport.Write(directory);
    }
}
