using System.Reflection;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;

static class EventRelicOfferChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        const BindingFlags PublicInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly;

        foreach (var (type, name, expected) in new[]
        {
            (typeof(RelicTrader), "_ownedRelics", typeof(IReadOnlyList<RelicModel>)),
            (typeof(RelicTrader), "_newRelics", typeof(IReadOnlyList<RelicModel>)),
            (typeof(MuseumOfTorture), "_offeredRelic", typeof(RelicModel)),
            (typeof(WelcomeToWongos), "_featuredItem", typeof(RelicModel)),
            (typeof(ThermaeNonupeipe), "_drinkRelic", typeof(RelicModel)),
            (typeof(EventModel), "_currentOptions", typeof(List<EventOption>))
        })
        {
            var field = type.GetField(name, Instance);
            check(field is { IsPrivate: true } && field.FieldType == expected,
                $"{type.Name}.{name} is a private initialized-state source of type {expected.Name}");
        }

        var dollChoice = typeof(DollRoom).GetNestedType("DollChoice", BindingFlags.NonPublic);
        var dolls = typeof(DollRoom).GetField("_dolls", Static);
        check(dollChoice is { IsNestedPrivate: true, IsValueType: true } &&
            dolls is { IsPrivate: true, IsInitOnly: true } && dolls.FieldType == dollChoice.MakeArrayType(),
            "DollRoom._dolls is a static readonly array of the private DollChoice struct");
        check(dollChoice?.GetField("relic", PublicInstance)?.FieldType == typeof(RelicModel),
            "DollChoice.relic is the actual RelicModel linked by DollRoom.OptionFromChoice");

        foreach (var (type, name, expected) in new[]
        {
            (typeof(EventModel), nameof(EventModel.Description), typeof(LocString)),
            (typeof(EventOption), nameof(EventOption.Title), typeof(LocString)),
            (typeof(EventOption), nameof(EventOption.Description), typeof(LocString)),
            (typeof(EventOption), nameof(EventOption.Relic), typeof(RelicModel))
        })
            check(type.GetProperty(name, PublicInstance)?.PropertyType == expected, $"{type.Name}.{name} declares {expected.Name}");
    }
}
