using Studio.Authoring;

namespace Sv.Unity.Editor.Studio
{
    public sealed class SvPackExport : IJsonExport
    {
        public string Id => "com.sv.unity.v4";

        public string DisplayName => "sv pack and starting scenario";

        public bool CanExport => SvJsonExport.CanExport;

        public void Write(string directory) => SvJsonExport.Write(directory);
    }
}
