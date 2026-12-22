using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace STS2_MCP;

public static partial class McpMod
{
    // player.known_draw_top_uids: 自分の操作で山札の一番上に置いた札のうち、今も一番上から続けて並んでいると
    // 人間に分かるもの。index 0 が次に引く札。それ以外の山札の順は出さない。
    //
    // 入れるのは、見えている山（手札・捨て札・廃棄札・プレイ中）から CardPileCmd.Add の Top で 1 枚だけ動いた札だけ
    // （Headbutt などの選んだ札、ShiningStrike・ReboundPower・NostalgiaPower のプレイした札）。
    // 山札の中からの移動（KiChant）、生成札（AeonglassDominionPower）、固有（MoveToTopInternal）、
    // シャッフルの並べ替え（PerfectFit）は入れない。迷う操作はすべて空に戻す。
    private sealed class KnownDrawTop
    {
        internal readonly List<CardModel> Cards = new();
        // 最後に確かめたときの山札の各札の見た目。見分けのつかない札の片方だけが変わったことを見つける。
        internal Dictionary<CardModel, string> Looks = new(ReferenceEqualityComparer.Instance);
        // 見分けのつかない札が下にある先頭の札が抜けたとき、ドローと分かれば戻す残り。
        internal (CardModel Card, List<CardModel> Below)? IfDrawn;

        internal void Forget()
        {
            Cards.Clear();
            IfDrawn = null;
        }
    }

    // 札の山は PlayerCombatState ごとに作られるので、次の戦闘・やり直した戦闘は空から始まる。
    private static readonly ConditionalWeakTable<CardPile, KnownDrawTop> _knownDrawTops = new();
    private static bool _knownDrawTopTracking;

    private static void KnownDrawTopAdding(CardPile pile, CardModel card, int index, PileType? from, PileAddScope? scope)
        => UpdateKnownDrawTop(pile, known =>
        {
            known.IfDrawn = null;
            ReconcileKnownDrawTop(known, pile);
            // 2 枚以上を一度に置いたときの順は、人間に見えると確かめていないので入れない。
            bool placed = index == 0 && scope is { Position: "top", Requested: PileType.Draw, Cards.Count: 1 }
                && from is PileType.Hand or PileType.Discard or PileType.Exhaust or PileType.Play;
            if (placed)
            {
                known.Cards.Insert(0, card);
                known.Looks = CardLooks(pile.Cards.Append(card));
            }
            else if (index >= 0) known.Forget(); // 無作為の位置、変化の置き換え、見えない札の上置き
            else if (known.Cards.Count > 0) known.Looks[card] = CardLook(card); // 一番下
        });

    private static void KnownDrawTopRemoving(CardPile pile, CardModel card)
        => UpdateKnownDrawTop(pile, known =>
        {
            known.IfDrawn = null;
            ReconcileKnownDrawTop(known, pile);
            if (known.Cards.Count == 0) return;
            string look = known.Looks[card];
            bool ambiguous = pile.Cards.Any(other => !ReferenceEquals(other, card) && known.Looks[other] == look);
            if (!ambiguous)
            {
                known.Cards.Remove(card);
                return;
            }
            // 同じ見た目の札がほかにもあると、抜けたのが上に置いた方かは人間に分からない（Uproar・Catastrophe の
            // 無作為の選択、ThievingHopper の盗み、山札の一覧からの選択）。その札から下を忘れる。
            int first = known.Cards.FindIndex(other => known.Looks[other] == look);
            if (first < 0) return;
            if (ReferenceEquals(known.Cards[0], card)) known.IfDrawn = (card, known.Cards.Skip(1).ToList());
            known.Cards.RemoveRange(first, known.Cards.Count - first);
        });

    // CardPileCmd.DrawInternal は山札の先頭を手札に移した直後に CombatHistory.CardDrawn を呼ぶ。
    // ドローは必ず先頭からなので、残りの順は分かったまま。
    private static void KnownDrawTopDrawn(CardModel card)
    {
        if (card.Owner?.PlayerCombatState?.DrawPile is not { } pile) return;
        UpdateKnownDrawTop(pile, known =>
        {
            if (known.IfDrawn is { } drawn && ReferenceEquals(drawn.Card, card)) known.Cards.AddRange(drawn.Below);
            known.IfDrawn = null;
        });
    }

    // CardPile.MoveToTopInternal・MoveToBottomInternal（初手の固有と一番下に置く札）と RandomizeOrderInternal。
    private static void KnownDrawTopReordering(CardPile __instance) => UpdateKnownDrawTop(__instance, known => known.Forget());

    private static void UpdateKnownDrawTop(CardPile pile, Action<KnownDrawTop> update)
    {
        if (pile.Type != PileType.Draw || (_headlessCombat && HeadlessSpeculating)) return;
        var known = _knownDrawTops.GetOrCreateValue(pile);
        try { update(known); }
        catch (Exception ex)
        {
            known.Forget();
            GD.PrintErr($"[STS2 MCP] known draw top forgotten: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void ReconcileKnownDrawTop(KnownDrawTop known, CardPile pile)
    {
        if (known.Cards.Count == 0) return;
        // 追っていない操作で実際の先頭と食い違ったら、残りも信用しない。
        if (!known.Cards.SequenceEqual(pile.Cards.Take(known.Cards.Count), ReferenceEqualityComparer.Instance))
        {
            known.Forget();
            return;
        }
        // 見分けのつかなかった札の片方だけが変わると（HiddenGem のリプレイ）、上に置いた方が変わったのかは
        // 人間に分からない。uid を出すとそれが分かってしまうので、その札から下を忘れる。
        var looks = CardLooks(pile.Cards);
        int split = known.Cards.FindIndex(card => pile.Cards.Any(other =>
            known.Looks.TryGetValue(other, out var before) && before == known.Looks[card] && looks[other] != looks[card]));
        if (split >= 0) known.Cards.RemoveRange(split, known.Cards.Count - split);
        known.Looks = looks;
    }

    private static Dictionary<CardModel, string> CardLooks(IEnumerable<CardModel> cards)
        => cards.ToDictionary(card => card, CardLook, (IEqualityComparer<CardModel>)ReferenceEqualityComparer.Instance);

    // 人間が山札の一覧で札を見分ける値。ここに無い差は「見分けがつかない」に倒れ、忘れる側になる。
    private static string CardLook(CardModel card) => string.Join('|',
        card.Id.Entry, card.Type, card.CurrentUpgradeLevel, card.BaseReplayCount, card.ExtraReplayThisTurn,
        card.EnergyCost.GetWithModifiers(CostModifiers.Local),
        card.Enchantment?.Id.Entry, card.Enchantment?.Amount, card.Affliction?.Id.Entry, card.Affliction?.Amount,
        string.Join(',', card.GetKeywordsWithSources(KeywordSources.Local).Order()));

    private static List<string> BuildKnownDrawTopUids(CardPile pile)
    {
        if (!_knownDrawTopTracking) throw new InvalidOperationException("draw pile tracking is not installed");
        List<string> uids = [];
        UpdateKnownDrawTop(pile, known =>
        {
            ReconcileKnownDrawTop(known, pile);
            uids = known.Cards.Select(GetStableCardUid).ToList();
        });
        return uids;
    }
}
