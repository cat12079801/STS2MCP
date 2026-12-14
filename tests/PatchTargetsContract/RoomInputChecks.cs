using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;

internal static class RoomInputChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const BindingFlags DeclaredInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var (type, name, fieldType) in new[]
        {
            (typeof(NRestSiteRoom), "_room", typeof(RestSiteRoom)),
            (typeof(NRestSiteRoom), "_roomExiting", typeof(bool)),
            (typeof(NRestSiteButton), "_isUnclickable", typeof(bool)),
            (typeof(NHotkeyManager), "_blockingScreens", typeof(List<Node>))
        })
        {
            var field = type.GetField(name, DeclaredInstance);
            check(field?.IsPrivate == true && field.FieldType == fieldType,
                $"{type.Name} declares private {name} as {fieldType}");
        }
    }
}
