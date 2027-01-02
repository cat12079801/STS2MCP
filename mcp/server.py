"""MCP server bridge for Slay the Spire 2.

Connects to the STS2_MCP mod's HTTP server and exposes game actions
as MCP tools for Claude Desktop / Claude Code.
"""

import argparse
import asyncio
import json
import sys

import httpx
from mcp.server.fastmcp import FastMCP

mcp = FastMCP("sts2")

_base_url: str = "http://localhost:15526"
_trust_env: bool = True
_http: httpx.AsyncClient | None = None


def _sp_url() -> str:
    return f"{_base_url}/api/v1/singleplayer"


def _mp_url() -> str:
    return f"{_base_url}/api/v1/multiplayer"


def _profile_url() -> str:
    return f"{_base_url}/api/v1/profile"


def _compendium_url() -> str:
    return f"{_base_url}/api/v1/compendium"


def _wiki_url() -> str:
    return f"{_base_url}/api/v1/wiki"


def _profiles_url() -> str:
    return f"{_base_url}/api/v1/profiles"


def _get_client() -> httpx.AsyncClient:
    global _http
    if _http is None:
        # Must exceed the mod's own 10 s main-thread timeout, otherwise the client gives up at
        # the same moment the mod is about to answer 503 and the caller never learns that the
        # request was NOT executed (and is therefore safe to retry).
        _http = httpx.AsyncClient(timeout=httpx.Timeout(15), trust_env=_trust_env)
    return _http


async def _get(params: dict | None = None) -> str:
    r = await _get_client().get(_sp_url(), params=params)
    r.raise_for_status()
    return r.text


async def _post(body: dict, wait: bool = False) -> str:
    """POST a singleplayer action.

    With wait=True the mod holds the response until the game has settled and embeds the
    settled state, so the caller does not need a GET poll loop. That makes the request
    outlive the shared 15 s client timeout, hence the per-request override: the mod's own
    settle timeout is 10 s on top of the 10 s main-thread timeout.
    """
    if not wait:
        r = await _get_client().post(_sp_url(), json=body)
    else:
        r = await _get_client().post(
            _sp_url(), json={**body, "wait": True}, timeout=httpx.Timeout(35)
        )
    r.raise_for_status()
    return r.text


async def _mp_get(params: dict | None = None) -> str:
    r = await _get_client().get(_mp_url(), params=params)
    r.raise_for_status()
    return r.text


async def _mp_post(body: dict) -> str:
    r = await _get_client().post(_mp_url(), json=body)
    r.raise_for_status()
    return r.text


async def _profile_get() -> str:
    r = await _get_client().get(_profile_url())
    r.raise_for_status()
    return r.text


async def _compendium_get() -> str:
    r = await _get_client().get(_compendium_url())
    r.raise_for_status()
    return r.text


async def _wiki_get(query: str, item_type: str = "all", limit: int = 10, scope: str = "discovered") -> str:
    r = await _get_client().get(
        _wiki_url(),
        params={"query": query, "item_type": item_type, "limit": limit, "scope": scope},
    )
    r.raise_for_status()
    return r.text


async def _profiles_get() -> str:
    r = await _get_client().get(_profiles_url())
    r.raise_for_status()
    return r.text


async def _profiles_post(body: dict) -> str:
    r = await _get_client().post(_profiles_url(), json=body)
    r.raise_for_status()
    return r.text


async def _wait_for_profile(profile_id: int, fallback: str) -> str:
    last_profiles: dict | None = None
    for _ in range(30):
        await asyncio.sleep(0.1)
        profiles_text = await _profiles_get()
        profiles = json.loads(profiles_text)
        last_profiles = profiles
        if profiles.get("current_profile_id") == profile_id:
            return json.dumps(
                {
                    "status": "ok",
                    "message": f"Switched to profile {profile_id}",
                    "current_profile_id": profile_id,
                    "profiles": profiles.get("profiles", []),
                },
                indent=2,
            )

    return json.dumps(
        {
            "status": "error",
            "error": f"Timed out waiting for profile {profile_id} to become active",
            "current_profile_id": (
                last_profiles.get("current_profile_id")
                if isinstance(last_profiles, dict)
                else None
            ),
            "profiles": (
                last_profiles.get("profiles", [])
                if isinstance(last_profiles, dict)
                else []
            ),
            "initial_response": fallback,
        },
        indent=2,
    )


def _handle_error(e: Exception) -> str:
    if isinstance(e, httpx.ConnectError):
        return "Error: Cannot connect to STS2_MCP mod. Is the game running with the mod enabled?"
    if isinstance(e, httpx.HTTPStatusError):
        return f"Error: HTTP {e.response.status_code} — {e.response.text}"
    return f"Error: {e}"


# ---------------------------------------------------------------------------
# General
# ---------------------------------------------------------------------------


@mcp.tool()
async def get_game_state(format: str = "markdown") -> str:
    """Get the current Slay the Spire 2 game state.

    Returns the full game state including player stats, hand, enemies, potions, etc.
    全モンスターの battle.enemies[].move_state は現在の行動 ID・follow-up ID・
    ゲームの行動ログ末尾 ID・遷移可否を含む。四値の読取成功時だけ readable=true。
    スタン時も実際の復帰先を読み、分岐先の事前抽選や履歴からの推測はしない。
    取得不能の項目は null・unavailable_reasons・warnings、旧 MOD の欠落は unknown。
    Markdown は行動 ID と follow-up を短く表示する（schema 4 のときの追加）。
    schema 6 で move_state に has_follow_up・must_perform_once・current_state_id・current_state_registered・initial_state_id・
    performed_first_move・spawned_this_turn・state_log（[{id,is_move}] の全要素）・is_stun・stun_handler
    （CreatureCmd.Stun が包んだ処理。no-op か起床などの許可リストの名前）と inputs_readable を足した。
    敵の行に slot_name、battle に enemy_move_context（ascension_levels・is_dread・game_mode・
    combat_player_count・encounter_slots と占有個体・game_assembly_sha256）を出す。
    battle.enemies[].intents[] の Attack / DeathBlow は attack（readable・base_damage・hits・
    resolved_damage）を持つ。base_damage は補正前の素値（decimal の文字列）、hits は回数、
    resolved_damage はローカルのプレイヤーへの 1 ヒットの解決値。ラベルから逆算しない。
    読めない値は null・unavailable_reasons・warnings。
    battle.enemies[].combat_state は許可リストの敵だけ。滝の巨人は is_about_to_blow（bool）と
    steam_eruption_damage・current_pressure_gun_damage・steam_boost_amount・
    pressurize_amount・stomp_damage・ram_damage・pressure_up_damage・siphon_heal（int）。
    schema 6 で行動の分岐・効果量に効く private の現在値を足した（Nibbit is_alone/is_front、
    Fabricator last_spawned_id/last_spawned_readable、TwoTailedRat turns_until_summonable/
    call_for_backup_count など。一覧は docs/raw-full.md）。schema 1.1.0 で台詞の印（GremlinMerc
    has_spoken、KinPriest speech_used。分岐の先は台詞だけ）を足した。儀式の status 行は was_just_applied_by_enemy。
    schema 1.2.0 で、棚卸し（docs/state-inventory.md）で public と分類した内部状態を、分類表から生成した
    許可リストで読み、カード・パワー・レリック・player・battle の行の internal_state に出す（解決中の札の uid、
    Rampage などの extra_damage、後悔の cards_in_hand_at_turn_end、パワーの amount_on_turn_start、レリックの status・is_wax、除去の回数など。
    一覧は docs/raw-full.md）。schema 1.3.0 で、全パワーの行の internal_state に付与元の applier_combat_id と
    対象の target_combat_id（Creature の combat_id。無ければ null）を足した。呪術の行の直下の applier_combat_id・
    applier_readable は、その値を写したもの。
    schema 1.4.0 で、戦闘中に出る選択画面（state_type が *_select のもの。hand_select、グリッドと
    choose-a-card の card_select〔計略・未来視の雫の山からの選択も〕、bundle_select、relic_select）すべてに、
    戦闘の画面と同じ battle を付けた。戦闘の外の選択画面には付けない。
    schema 1.5.0 で、無色 4 札の入力を足した。player.combat_history.card_plays_finished_this_combat
    （金の斧。戦闘全体・全員の完了したカードの数）、player.other_character_attack_generation_pool（スプラッシュの
    抽選前の候補）、player.transformation_options（エントロピーの戦闘だけ。札ごとの変化の候補）、戦闘中の
    hand_select・card_select の choice_source（選択を開いた CardSelectCmd の入口、PlayerChoiceContext の連鎖と
    model stack、進行中のカードのプレイ、上のモデルが走らせているフックとその後に残る listener）。
    schema 1.6.0 で、player.combat_history.card_resolution_events（戦闘全体の所有者のドロー・
    プレイの開始と完了・生成を、本体の履歴の順のまま手番の境界をまたいで並べた列）を足した。
    schema 1.7.0 で、battle.enemies[].hp_display_is_infinite（本体の
    HpDisplayExtensions.IsInfinite(Creature.HpDisplay)。硬い殻の上限到達・滝の巨人の
    死亡の継続で true。ヘル・レイザーの自動プレイの上限の判定の入力。プレイヤーの行には出さない）を足した。
    schema 1.8.0 で、その列に山札からの自動プレイ（CardPileCmd.AutoPlayFromDrawPile。カスケード・
    荒廃・騒乱など）の予約の行（auto_play_reservation〔call_id・parent_call_id・parent・
    parent_play_started_index・requested_count・position・force_exhaust〕、Play に移して表で見せた札の
    auto_play_reserved〔reserve_index・uid〕、CardCmd.AutoPlay に渡した札の auto_play_dispatch）と、
    play の行の reservation（{call_id, reserve_index} か null）を足した。まだ移していない山札の札は出さない。
    schema 3.18.0 で、その列の全行に記録した時点の turn_number（所有者）・round・side を、
    player.combat_history に orbs_channeled_this_combat（この戦闘で作ったオーブの {ID: 数}）を足した。
    schema 3.22.0 で、play の行に energy_value（数えられるコスト。自動プレイは払わなくても札のコスト）を足した。
    schema 1.9.0 で、choice_source.await_chain（選択を待っている async の呼出しを内側から外へ並べた frames。
    Hook.AfterPlayerTurnStart / AfterShuffle の走っている段〔awaiting〕と後の段〔following〕、その段が始まったときの
    列での位置と後ろでいま走る listener〔山札にあった札は order: null〕、シャッフル・ドローの残り〔remaining_draws・
    from_hand_draw〕・山札からの自動プレイの予約〔reservation_call_id〕、手番の初めの残りの段、shuffle_origin）を足した。
    schema 1.10.0 で、battle.combat_log（戦闘の出来事の通し列。行は seq の順で、通知〔上書きする listener〕・履歴〔ドロー・
    プレイ・被ダメージ・ブロック・パワー・敵の行動など〕・山の移動・シャッフル・札／敵／HP／ブロック／エナジー／ポーション／
    パワーの命令・Modify* の結果と修正したモデル・光った効果・手番の段階・選択の結果。既定は最後の 100 行と
    今の手番の全部〔turn_first_seq から〕、
    ?combat_log_since=<seq> でその seq から。山札の順は出さない）、全選択画面の decision_context（入口・開いた元・
    開いた時点の seq・choice_source）、player.potion_generation_pool、手札の energy_cost.x_value_if_played、
    ended_combat.combat_log を足した。
    schema 1.11.0 で、battle.enemies[].can_receive_powers（Creature.CanReceivePowers。パワーを付けられるか。
    PowerCmd.Apply の条件で、hittable と違い死亡では false にならない）を足した。
    schema 1.13.0 で、戦闘中の醸造の候補・条件付き可否・通知を player.entropic_brew_pool、
    成立した使用を player.combat_history.potion_uses、歯のあるランの修飾子を run.internal_state.modifier_ids に出す。
    schema 1.12.0 で、戦闘の札の行の internal_state.deck_version_id（CardModel._deckVersion。戦闘の開始時に
    デッキから写した札は元の札のモデルの id、戦闘中に作られた札は null）と、山札・捨て札・廃棄・プレイ中の
    行の rarity（手札と同じ CardModel.Rarity の列挙名）を足した（泥棒バッタの窃盗の候補）。
    schema 1.14.0 で、battle.attempt_identity（起動と戦闘の試行）と戦闘中 choose の
    decision_context.choice_identity（実呼出し）を出す。対応する combat_log の selection 行にも
    choice_identity と chooser_player_id が付く。choice_source.await_chain には Hook.BeforeHandDraw の
    通常段・Late 段と、停止中の列での位置・残りの listener が出る。
    schema 1.15.0 は戦闘の多段攻撃の入力を出す。player.combat_history の所有者別集計、
    手札と 4 パイルの star_cost_state の星 X、player.arrow_state の矢枠と刺突。
    ゲームの getter・フィールドの現在値で、false・0 も実値、失敗は null・理由・warnings。
    schema 1.16.0 では戦闘中の player.pets にワッピーの生死、戦闘ログと共通の combat_id、
    表示によらない power_ids を出す。所持時の空配列、HP 0 の個体行、取得失敗の null を区別する。
    schema 3.23.0 で、残りのペット（パエルの肉兵など）の行と、オスティの行の combat_id を足した。
    schema 3.24.0 では、ネオーの画面に第 1 層の地図を event.map として出す。
    schema 3.25.0 では、ネオーの精密なハサミ・危険な大鋏の祝福に event.options[].deck_targets.rows[].is_removable、
    祝福から開く削除一覧に card_select.cards[].deck_index を出す。
    schema 3.26.0 では、イベントのカード報酬に random_effect_inputs.hook_check と、各 card_rewards[] の
    creation_source、reward_context、group_index、hook_effects、hooks_clear を出す。
    schema 3.27.0 では、本人の有効な卵に対応する強化可能な候補にも card_rewards[].candidates[].upgrade_after を出す。
    schema 3.28.0 では、休憩所の料理で開く除去一覧に card_select.cards[].deck_index、
    料理ボタンのある休憩所の player.deck[] に tags と is_removable を出す。
    schema 3.28.0 では、player.orbs[] のグラスに internal_state.passive_value（補正前の残り）、
    ダークに internal_state.evoke_value（累積解放値）を出す。読取失敗は null と unavailable_reasons、
    型を解決できない場合は欄の欠落で示す。いずれも warnings に該当欄を出す。
    schema 3.28.0 では、イベントの変化、博物館の呪い、ガラクタの山の札に random_effect_inputs の
    hook_check、hook_effects、hooks_clear を出す。検査完了と作用の有無は別々に確認できる。
    schema 3.29.0 では、標準単人の移動可能な安定地図に map.event_context を出す。
    現在地域、ラン全体の既出イベント ID の集合、解放、本人のペット・レリック・恒久デッキの判定入力を返す。
    欠測は null と unavailable_reasons で示す。
    schema 1.17.0 は表示中の対象エンシェント6候補に event.options[].deck_targets を出す。
    各行は player.deck の位置・ID と対応し、候補ごとの札の判定と既存のエンチャント ID を持つ。
    schema 1.18.0 は無色ポーションを持つ戦闘に player.colorless_potion_generation_pool を出す。
    三択ポーションに既存の介入源がある安定した戦闘入力には player.choice_potion_context を出す。
    schema 1.19.0 は味方が 2 体以上の戦闘に player.internal_state.combat_id を出す。
    本人の所属や ID、公開条件が確認できない場合は同じ欄に null と項目別の理由・warnings を返す。
    schema 1.20.0 は何でも屋+ が手札にある安定した戦闘入力に player.jack_observation_context を出す。
    schema 2.5.0 は豊穣+ が手札にある安定した戦闘入力に player.abundance_observation_context を出す。
    敵の status[] の THIEVERY_POWER は stolen_gold（盗んだ累計の int）と
    target_player_id、HEIST_POWER は target_player_id を持つ。対象ごとの別行で、
    hidden_in_ui の行にも付く。Target が無い・読めないときは null・理由・warnings。
    所有レリックは戦闘中・戦闘外とも vars（変数名→数値の現在の BaseValue）を含む。
    小数は保持し表示文字列は除外する。取得失敗時は vars を null にし、
    unavailable_reasons.vars と warnings に記録する（schema 12。1 変数の失敗はその名前だけ null）。
    During combat, allowlisted owned relics also include combat_state (usage flags
    and counters); absent fields are unknown, not false. Markdown adds short notes.
    schema 12 で苦無・手裏剣・扇子・鎖鎌・レターオープナー・懐中時計の手番の数と
    オリハルコンの should_trigger を combat_state に足した。戦闘をまたぐ保存カウンタ
    （ヌンチャク・音叉・Happy Flower など）は戦闘中・戦闘外とも relics[].run_state に出す。
    戦闘中の player.combat_history.any_manual_cards_played_this_turn は所有者の
    この手番の手動プレイ完了の有無（bool）。取得失敗は null・理由・warnings。
    パエルの眼はレリック側の使用・参加フラグも使い、WhisperingEarring 所持の
    turn_number == 1 をプレイ済み扱いにする。旧 MOD の欠落は unknown と扱う。
    schema 7 で戦闘の札の行（手札・4 パイル・choose の候補）と ready の upgrade_preview に
    retain_this_turn・single_turn_retain・sly_this_turn・single_turn_sly・base_replay_count・
    extra_replay_this_turn・enchanted_replay_count（Mad Science は tinker_time_rider）、enchantment に
    dynamic_vars を足した。爆弾の status 行は damage、インフェルノ・深紅の衣は self_damage、
    威風堂々は cards_left と already_applied。戦闘中の選択画面の候補行は combat_instance
    （パイルの札は source=pile と uid、パイルに無い候補は source=detached と values）。
    false・0 は実値、読めない値は null・理由・warnings。
    schema 8 で弱化（DAMPEN_POWER）の status 行に caster_combat_ids（付与した敵の
    enemies[].combat_id の昇順）と downgraded_cards（{uid, uid_known, card_id,
    original_upgrade_level}。uid registry に無い札は uid=null・uid_known=false）を足した。
    schema 9 ですべての status 行（player・敵・ペット、hidden_in_ui・最小行も）に
    type_for_current_amount（PowerModel.TypeForCurrentAmount。負の筋力は type が Buff のまま
    Debuff）と is_temporary_power（ITemporaryPower を実装するか）を足した。type は従来どおり
    PowerModel.Type。読めないときは null・理由・warnings。
    schema 10 で hand_select.cards[].index を NPlayerHand.ActiveHolders の位置（combat_select_card が
    押す位置。札の無い holder は詰めない）にし、行に uid・enabled、画面に min_select・max_select・
    peeking を足した。selected_cards は常に返し（{index, id, name, uid}、空は []、読めなければ null）。
    すべての state に scenario_capabilities（setup_guard・selection_uid・potion_availability の版。
    0 は未実装）を足した。combat_select_card / deck_select_card の expected_uid は index の現個体の
    uid と照合し、違えば何も押さない。
    schema 11 で player.potions[] の所持行すべてに can_use_now（true / false / 読めなければ null）・
    valid_target_entity_ids（敵の entity_id、プレイヤーは player:<player_id>、対象を指定しない瓶は []、
    読めなければ null）・can_use_now_reason（使用可は null、禁止の理由、読めなければ unobserved:<段>）を
    足した。use_potion の expected_potion_id で使う直前に照合する。potion_availability は 1。
    schema 12 ですべての status 行（player・敵・ペット、hidden_in_ui・最小行も）に dynamic_vars
    （パワー自身の DynamicVars の {変数名: BaseValue}。StringVar は除く。変数が無ければ {}、
    読めなければ null・理由・warnings、変数ごとの失敗はその名前だけ null）を足した。パワーの量は
    説明文でなくこれを読む。型ごとの damage・self_damage・cards_left などは従来どおり。
    同じく private Data・フィールドの値を型ごとに足した（血の沸騰 played_cards、カラミティ・
    絞殺 amounts_for_played_cards、ヘル・レイザー infinite_auto_plays_this_turn・
    auto_playing_cards、オートメーション cards_left、闇の抱擁 ethereal_count、巨大化
    has_command_to_modify、硬い殻 damage_received_this_turn、適応・再結合・幻影 is_reviving、
    幻影 follow_up_state_id、ネメシス should_apply_intangible、怠惰・軟化 cards_played_this_turn、
    希望の道標 has_already_been_given_block、盗む stolen_card、悪夢 selected_card〔uid は選んだ手札の札、copy は次の手番に
    手札へ入る複製の中身〕）。札は既存の uid registry の uid で、
    無い札は uid_known=false。
    The state_type field indicates the current screen (combat, map, event, shop,
    fake_merchant, etc.).
    schema 2.6.0 は発見の使用前に player.discovery_observation_context を出す。選択と skip は
    expected_selection_id を使って現在の可視 choose の選択 ID に束縛できる。
    契約の版は schema（semver の文字列。現在 "2.7.0"）で返す。規則の正本は docs/raw-full.md の
    「Common Top-Level Fields」。MAJOR は後方互換の無い変更（既存の項目の意味・型・形の変更、
    項目・アクション・列挙の値・state_type の削除・改名、構造の変更）、MINOR は後方互換の追加
    （項目・アクション・任意の引数・state_type・既存の列挙の新しい値。版でなく項目の有無と
    unavailable_reasons / warnings で検出し、知らない値は未観測として安全側で止める）、PATCH は
    契約を変えない直し。上の「schema N」は非推奨の整数 schema_version の版で、12（schema 1.0.0）で固定。

    Args:
        format: "markdown" for human-readable output, "json" for structured data.
    """
    try:
        return await _get({"format": format})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def menu_select(option: str, seed: str | None = None, ascension: int | None = None) -> str:
    """Select a visible menu option.

    Use with state_type "menu" or "game_over". Covers main-menu navigation,
    singleplayer / multiplayer submenus, multiplayer host & join lobbies,
    multiplayer load lobby (resume saved co-op run), character select for SP
    and MP (with `unready` once readied in MP), profile switching, timeline
    controls, tutorial prompts, blocking popups, and game-over main-menu return.
    On menu_screen "settings" (reported both on the main menu and mid-run) the
    only option is "back", which closes the screen and returns to what was under it.

    On menu_screen "pause" (the in-run pause menu, opened with open_pause_menu):
      - "resume" (aliases back / close / continue) returns to the run.
      - "settings" and "compendium" open screens that "back" leaves again.
      - "give_up" (alias abandon) ABANDONS THE RUN PERMANENTLY. It opens the
        game's confirmation popup, which the next state reports as menu_screen
        "popup"; it is never auto-confirmed, so answer it with "yes" or "no".
      - "save_and_quit" (alias main_menu) saves and returns to the main menu,
        where "continue" resumes the run. "disconnect" appears in multiplayer.
    On the screens the pause menu opens the only option is "back".

    Multiplayer flow tips:
      - On menu_screen "multiplayer_join", use refresh / back / join_<index> /
        join_<player_id> (e.g. "join_0" or "join_76561198000000000").
      - On menu_screen "multiplayer_load_lobby", use confirm (or embark) to
        ready up; the run resumes once everyone is connected and ready.
      - On menu_screen "character_select" while in MP, the state includes a
        `lobby` block with the roster, ready states, and ascension; "unready"
        becomes available after you confirm/embark.

    Args:
        option: Option ID from the current menu state's options list. If an
            option is listed under blocked_options, selecting it returns the
            API's manual-action response instead of forcing UI entry.
        seed: Optional seed for supported embark flows. Standard mode rejects seeds.
        ascension: Optional ascension level, applied on character select before the
            option is handled. Send it with the character pick, with confirm/embark,
            or on its own (with option ""). The current level and the unlocked
            maximum are reported as `ascension` / `max_ascension` in state.
    """
    body: dict = {"action": "menu_select", "option": option}
    if seed is not None:
        body["seed"] = seed
    if ascension is not None:
        body["ascension"] = ascension
    try:
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def open_pause_menu() -> str:
    """Open the in-run pause menu (the top-bar gear / Esc).

    This is the only API route out of a run: the state that follows is
    state_type "menu", menu_screen "pause", and menu_select drives it from
    there. Requires a run in progress; it answers `already_open: true` when the
    menu is already up, and errors when another screen is stacked on top of it
    (leave that with menu_select "back") or while a card is still being played.

    WARNING: on that menu "give_up" abandons the run permanently (it asks for
    confirmation first) and "save_and_quit" ends the session at the main menu.
    """
    try:
        return await _post({"action": "open_pause_menu"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def timeline_reveal_epochs() -> str:
    """Reveal every obtained-but-unrevealed timeline epoch.

    A finished run leaves its epochs "obtained". Until they are revealed the main
    menu hides `singleplayer`, so no new run can be started. Call this from the
    main menu and repeat until the response has `done: true`; `pending_epoch_ids`
    shows what is left. It opens the Timeline, reveals each pending epoch through
    the game's own reveal path (granting the epoch's unlocks and writing progress),
    and returns to the main menu when finished.
    """
    try:
        return await _post({"action": "timeline_reveal_epochs"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def get_profile() -> str:
    """Get the current profile's persistent progress summary.

    Includes character stats, discovered content, achievements, epochs, and global
    run totals for the active profile.
    """
    try:
        return await _profile_get()
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def get_compendium() -> str:
    """Get the active profile's Compendium-shaped progress summary.

    Mirrors the visible Compendium cards: Card Library, Relic Collection,
    Potion Lab, Bestiary, Character Stats, and Run History. This is a
    profile-level view, so it is useful at the main menu as well as during a run.
    Card/relic/potion rules text is still supplied by game state when those
    objects are visible in run-specific contexts.
    """
    try:
        return await _compendium_get()
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def search_wiki(query: str, item_type: str = "all", limit: int = 10, scope: str = "discovered") -> str:
    """Search card and relic wiki entries.

    Uses fuzzy matching so agents can ask for a card or relic by approximate
    name without receiving the entire game catalog. Card results include both
    base and upgraded variants when the card can be upgraded.

    Args:
        query: Search text such as "ironclad perfect strike" or "silver spoon".
        item_type: "all", "card", or "relic".
        limit: Maximum results to return. Defaults to 10; the mod clamps it to
            a bounded maximum.
        scope: "discovered" (default) searches only what the active profile has
            already seen. "all" searches the full catalog — use it when a card
            or relic on offer generates something this profile has never held.
            Every result carries a `discovered` flag either way.
    """
    try:
        return await _wiki_get(query, item_type, limit, scope)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def list_profiles() -> str:
    """List the three profile slots and identify the active slot.

    The has_data field indicates whether a slot currently has progress data.
    """
    try:
        return await _profiles_get()
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def switch_profile(profile_id: int) -> str:
    """Switch to a profile slot through the game's profile UI.

    Use an empty slot to create or enter a fresh profile for testing. This cannot
    be used while a run is in progress.

    Args:
        profile_id: Profile slot to switch to. Must be 1, 2, or 3.
    """
    try:
        body = {"action": "switch", "profile_id": profile_id}
        result = await _profiles_post(body)
        try:
            parsed = json.loads(result)
            if parsed.get("status") == "error":
                return result

            message = parsed.get("message", "")
            if isinstance(message, str) and message.startswith("Opened profile screen"):
                for _ in range(20):
                    await asyncio.sleep(0.1)
                    state_text = await _get({"format": "json"})
                    state = json.loads(state_text)
                    if state.get("menu_screen") == "profile_select":
                        result = await _profiles_post(body)
                        parsed = json.loads(result)
                        if parsed.get("status") == "error":
                            return result
                        break
            result = await _wait_for_profile(profile_id, result)
        except json.JSONDecodeError:
            pass
        return result
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def delete_profile(profile_id: int) -> str:
    """Delete an inactive profile slot.

    The active profile cannot be deleted through this tool. Switch away first if
    you intend to remove a slot after backing up any data you need.

    Args:
        profile_id: Profile slot to delete. Must be 1, 2, or 3.
    """
    try:
        return await _profiles_post({"action": "delete", "profile_id": profile_id})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def use_potion(slot: int, target: str | None = None, wait: bool = False,
                     expected_potion_id: str | None = None) -> str:
    """Use a potion from the player's potion slots.

    Works both during and outside of combat. Combat-only potions require an active battle.
    Each held `player.potions[]` row says whether it can be used now: `can_use_now`
    (true / false / null = unreadable), `valid_target_entity_ids` and `can_use_now_reason`.

    Args:
        slot: The belt slot from game state `player.potions[].slot` — not a position
            in the potions list. After using the potion in slot 0, the remaining one
            is still slot 1.
        target: Target enemy, as either its entity_id ("JAW_WORM_0") or its combat_id
            ("3"). Required for enemy-targeted potions unless exactly one enemy is
            alive, in which case it is chosen automatically. With expected_potion_id it
            must be one of the row's valid_target_entity_ids (omit it for a potion used
            directly or one with no creature target); no enemy is picked for you.
        expected_potion_id: The potion id the caller read in that slot (e.g.
            "FIRE_POTION"). When given, the slot, the can-use-now verdict and the target
            are checked again right before the potion is used; any mismatch uses nothing
            and the error carries `potion_check`.
        wait: Hold the response until the game has settled (animations, card
            resolution and the redraw finished) and return the settled state with it,
            instead of answering as soon as the action was dispatched. Saves a
            follow-up get_game_state(). The reply adds `settled`, `changed`,
            `waited_ms`, `polls` and `state`. If the fight ended during the action, the
            reply also carries `ended_combat` (schema 1.8.0): 戦闘が終わった時点の
            card_resolution_events（終戦後の state には combat_history が無い）。wait=True で
            settled の応答のものだけを信じる。
    """
    body: dict = {"action": "use_potion", "slot": slot}
    if target is not None:
        body["target"] = target
    if expected_potion_id is not None:
        body["expected_potion_id"] = expected_potion_id
    try:
        return await _post(body, wait=wait)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def sell_potion(slot: int) -> str:
    """Sell a potion to the merchant by using it on them.

    Foul Potion's second mode is worth 100 gold. Only valid in a shop or fake
    merchant, and only for potions that have a merchant interaction — shop state
    lists those under `sellable_potions`.

    Args:
        slot: The belt slot from game state `player.potions[].slot`.
    """
    try:
        return await _post({"action": "sell_potion", "slot": slot})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def discard_potion(slot: int) -> str:
    """Discard a potion from the player's potion slots to free up space.

    Use this when all potion slots are full and you need room for incoming potions
    (e.g. before collecting a potion reward).

    Args:
        slot: Potion slot index to discard (as shown in game state).
    """
    try:
        return await _post({"action": "discard_potion", "slot": slot})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def prepare_reward_potion(
    mode: str,
    expected_input_id: str,
    reward_id: str,
    screen_revision: str,
    potion_id: str,
    slot: int,
    expected_potion_id: str,
    target: str | None = None,
    expected_reward_session_id: str | None = None,
) -> str:
    """Free one belt slot for an unopened potion offer on the current full rewards screen.

    Copy the exchange input ID, offer IDs, screen revision, and held slot and ID
    from the same JSON state. Use mode "use" with target "player:<player_id>",
    or mode "discard" with can_discard_now=true and no target. Pass the reward
    session ID for Crystal Sphere rewards. Read state again and match the operation
    ID and completed preparation before attempting a guarded claim.
    """
    body = {
        "action": "prepare_reward_potion", "mode": mode,
        "expected_input_id": expected_input_id, "reward_id": reward_id,
        "screen_revision": screen_revision, "potion_id": potion_id,
        "slot": slot, "expected_potion_id": expected_potion_id,
    }
    if target is not None:
        body["target"] = target
    if expected_reward_session_id is not None:
        body["expected_reward_session_id"] = expected_reward_session_id
    try:
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def proceed_to_map(
    wait: bool = False,
    expected_treasure_input: str | None = None,
    expected_reward_session_id: str | None = None,
    expected_input_id: str | None = None,
) -> str:
    """Proceed from the current screen. Crystal Sphere rewards return to the sphere.

    Works from: rewards screen, rest site, shop, fake merchant, treasure.
    Does NOT work for events — use event_choose_option() with the Proceed option's index.

    Args:
        expected_treasure_input: Live treasure.input_id for normal exit. Omit for manual Skip.
        expected_reward_session_id: Live rewards.reward_session_id for Crystal Sphere rewards.
        expected_input_id: Live rewards.potion_exchange.input_id for guarded proceed from full rewards.
        wait: Hold the response until the game has settled (animations, card
            resolution and the redraw finished) and return the settled state with it,
            instead of answering as soon as the action was dispatched. Saves a
            follow-up get_game_state(). The reply adds `settled`, `changed`,
            `waited_ms`, `polls` and `state`. If the fight ended during the action, the
            reply also carries `ended_combat` (schema 1.8.0): 戦闘が終わった時点の
            card_resolution_events（終戦後の state には combat_history が無い）。wait=True で
            settled の応答のものだけを信じる。
    """
    try:
        body = {"action": "proceed"}
        if expected_treasure_input is not None:
            body["expected_treasure_input"] = expected_treasure_input
        if expected_reward_session_id is not None:
            body["expected_reward_session_id"] = expected_reward_session_id
        if expected_input_id is not None:
            body["expected_input_id"] = expected_input_id
        return await _post(body, wait=wait)
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Combat (state_type: monster / elite / boss)
# ---------------------------------------------------------------------------


@mcp.tool()
async def combat_play_card(
    card_index: int | None = None,
    target: str | None = None,
    card_uid: str | None = None,
    wait: bool = False,
) -> str:
    """[Combat] Play a card from the player's hand.

    Args:
        card_index: Index of the card in hand (0-based, as shown in game state).
        target: Target enemy, as either its entity_id ("JAW_WORM_0") or its
            combat_id ("3"). Required for single-target cards, except when only
            one enemy is alive, in which case it is chosen automatically.
        card_uid: The card's uid from game state (e.g. "STRIKE#2"). Preferred over
            card_index: it identifies the card instance itself and stays valid for
            the whole combat, so a multi-card plan does not need recomputing after
            every play.
        wait: Hold the response until the game has settled (animations, card
            resolution and the redraw finished) and return the settled state with it,
            instead of answering as soon as the action was dispatched. Saves a
            follow-up get_game_state(). The reply adds `settled`, `changed`,
            `waited_ms`, `polls` and `state`. If the fight ended during the action, the
            reply also carries `ended_combat` (schema 1.8.0): 戦闘が終わった時点の
            card_resolution_events（終戦後の state には combat_history が無い）。wait=True で
            settled の応答のものだけを信じる。

    card_index is a position in the hand, so playing a card shifts the indices of
    everything behind it; re-read state between plays if you use it.
    """
    if card_uid is None and card_index is None:
        return "Error: provide card_uid (preferred) or card_index."
    body: dict = {"action": "play_card"}
    if card_uid is not None:
        body["card_uid"] = card_uid
    if card_index is not None:
        body["card_index"] = card_index
    if target is not None:
        body["target"] = target
    try:
        return await _post(body, wait=wait)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def combat_end_turn(wait: bool = False) -> str:
    """[Combat] End the player's current turn.

    Args:
        wait: Hold the response until the game has settled (animations, card
            resolution and the redraw finished) and return the settled state with it,
            instead of answering as soon as the action was dispatched. Saves a
            follow-up get_game_state(). The reply adds `settled`, `changed`,
            `waited_ms`, `polls` and `state`. If the fight ended during the action, the
            reply also carries `ended_combat` (schema 1.8.0): 戦闘が終わった時点の
            card_resolution_events（終戦後の state には combat_history が無い）。wait=True で
            settled の応答のものだけを信じる。
    """
    try:
        return await _post({"action": "end_turn"}, wait=wait)
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# In-Combat Card Selection (state_type: hand_select)
# ---------------------------------------------------------------------------


@mcp.tool()
async def combat_select_card(card_index: int, expected_uid: str | None = None) -> str:
    """[Combat Selection] Select a card from hand during an in-combat card selection prompt.

    Used when a card effect asks you to select a card to exhaust, discard, etc.
    This is different from deck_select_card which handles out-of-combat card selection overlays.

    Args:
        card_index: 0-based `hand_select.cards[].index` (the hand holder position; a holder without
            a card leaves a gap, so indices need not be consecutive).
        expected_uid: Optional `hand_select.cards[].uid`. When given, the MOD checks that the card at
            card_index still has this uid and presses nothing otherwise.

    Rows with `enabled: false` (peeking, an overlay on top, no combat in progress) are refused
    with the reason instead of being pressed for nothing.
    """
    try:
        body = {"action": "combat_select_card", "card_index": card_index}
        if expected_uid is not None:
            body["expected_uid"] = expected_uid
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def combat_confirm_selection() -> str:
    """[Combat Selection] Confirm the in-combat card selection.

    After selecting the required number of cards from hand (exhaust, discard, etc.),
    use this to confirm the selection. Only works when the confirm button is enabled.
    """
    try:
        return await _post({"action": "combat_confirm_selection"})
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Rewards (state_type: rewards / card_reward)
# ---------------------------------------------------------------------------


@mcp.tool()
async def rewards_claim(
    reward_index: int | None = None,
    reward_id: str | None = None,
    screen_revision: str | None = None,
    expected_input_id: str | None = None,
) -> str:
    """[Rewards] Claim a reward from the post-combat rewards screen.

    Gold, potion, and relic rewards are claimed immediately.
    Card rewards open the card selection screen (state changes to card_reward).

    Args:
        reward_index: 0-based index of the reward on the rewards screen.
        reward_id: Reward ID on the current screen. Required for a guarded potion claim.
        screen_revision: Current rewards.screen_revision.
        expected_input_id: Completed rewards.potion_preparation.input_id for this reward.

    Note that claiming a reward may change the indices of remaining rewards, so refer to the latest game state for accurate indices.
    Claiming from right to left can help maintain more stable indices for remaining rewards, as rewards will always shift left to fill in gaps.
    """
    try:
        body = {"action": "claim_reward"}
        for key, value in (
            ("index", reward_index), ("reward_id", reward_id),
            ("screen_revision", screen_revision), ("expected_input_id", expected_input_id),
        ):
            if value is not None:
                body[key] = value
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def rewards_pick_card(card_index: int) -> str:
    """[Rewards] Select a card from the card reward selection screen.

    Args:
        card_index: 0-based index of the card to add to the deck.
    """
    try:
        return await _post({"action": "select_card_reward", "card_index": card_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def rewards_skip_card() -> str:
    """[Rewards] Skip the card reward without selecting a card.

    Skips specifically — it picks the Skip option by id, not whichever button is
    first. If a relic added its own alternative (see rewards_card_alternative),
    skipping does NOT take it.
    """
    try:
        return await _post({"action": "skip_card_reward"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def rewards_card_alternative(option_id: str) -> str:
    """[Rewards] Take one of the card reward's alternative options.

    The options are listed in game state under card_reward.alternatives. "Skip" is
    one of them; relics add others — Pael's Wing adds "SACRIFICE", which turns the
    reward into progress towards a relic. Skipping does not count as sacrificing,
    so use this rather than rewards_skip_card when you mean to take the relic's
    option.

    Args:
        option_id: The option_id from card_reward.alternatives (e.g. "SACRIFICE").
    """
    try:
        return await _post({"action": "select_card_reward_alternative", "option_id": option_id})
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Map (state_type: map)
# ---------------------------------------------------------------------------


@mcp.tool()
async def map_choose_node(node_index: int) -> str:
    """[Map] Choose a map node to travel to.

    Args:
        node_index: 0-based index of the node from the next_options list.
    """
    try:
        return await _post({"action": "choose_map_node", "index": node_index})
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Rest Site (state_type: rest_site)
# ---------------------------------------------------------------------------


@mcp.tool()
async def rest_choose_option(
    option_index: int | None = None,
    option_id: str | None = None,
) -> str:
    """[Rest Site] Choose a rest site option (rest, smith, dig, etc.).

    Prefer option_id: relics add options (Shovel's DIG, Girya, the Byrdonis egg),
    so the id says what you meant while a bare index is only meaningful against
    the state read you took it from.

    Args:
        option_id: The id from rest_site.options[].id (e.g. "HEAL", "SMITH", "DIG").
        option_index: 0-based rest_site.options[].index, if you have no id.
    """
    payload: dict = {"action": "choose_rest_option"}
    if option_id is not None:
        payload["option_id"] = option_id
    elif option_index is not None:
        payload["index"] = option_index
    try:
        return await _post(payload)
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Shop (state_type: shop)
# ---------------------------------------------------------------------------


@mcp.tool()
async def shop_purchase(item_index: int) -> str:
    """[Shop / Fake Merchant] Purchase an item from the shop.

    Works for both regular shops (state_type: shop) and the fake merchant
    event (state_type: fake_merchant). The fake merchant only sells relics.

    Args:
        item_index: 0-based index of the item from the shop state.
    """
    try:
        return await _post({"action": "shop_purchase", "index": item_index})
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Event (state_type: event)
# ---------------------------------------------------------------------------


@mcp.tool()
async def event_choose_option(option_index: int) -> str:
    """[Event] Choose an event option.

    Works for both regular events and ancients (after dialogue ends).
    Also used to click the Proceed option after an event resolves.

    Args:
        option_index: 0-based index of the option from the event state.
    """
    try:
        return await _post({"action": "choose_event_option", "index": option_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def event_advance_dialogue() -> str:
    """[Event] Advance ancient event dialogue.

    Click through dialogue text in ancient events. Call repeatedly until options appear.
    """
    try:
        return await _post({"action": "advance_dialogue"})
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Card Selection (state_type: card_select)
# ---------------------------------------------------------------------------


@mcp.tool()
async def deck_select_card(
    card_index: int, expected_uid: str | None = None, expected_selection_id: str | None = None,
    expected_pickup_input: str | None = None,
) -> str:
    """[Card Selection] Select or deselect a card in the card selection screen.

    Used when the game asks you to choose cards from your deck (transform, upgrade,
    enchant, remove, discard) or pick a card from offered choices (potions, effects).

    For deck selections: toggles card selection - a card that is already selected comes
    back out. The result reports `selected` and `selected_count`; game state carries
    `cards[].selected`, `selected_count` and `required_count`, so there is no need to
    count your own presses. For choose-a-card: picks immediately.

    Once `max_select` cards are selected the screen opens its preview by itself, and
    further selecting is refused until you confirm or cancel it.

    Args:
        card_index: 0-based index of the card (as shown in game state).
        expected_uid: Optional `card_select.cards[].uid` (rows carry one only during a combat).
            When given, the MOD checks that the grid / choose-a-card candidate at card_index
            still has this uid and presses nothing otherwise (checked before revealing a hidden
            screen and again after; a failed second check leaves the screen revealed).
        expected_selection_id: Optional `card_select.decision_context.choice_identity.selection_id`.
            Requires expected_uid and an exact match to the current visible combat choose screen.
        expected_pickup_input: Optional `card_select.pickup_choice.input_id` for a ready pickup choice.
            Pass it on its own as the guard, without expected_uid or expected_selection_id.
    """
    try:
        body = {"action": "select_card", "index": card_index}
        if expected_uid is not None:
            body["expected_uid"] = expected_uid
        if expected_selection_id is not None:
            body["expected_selection_id"] = expected_selection_id
        if expected_pickup_input is not None:
            body["expected_pickup_input"] = expected_pickup_input
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def deck_confirm_selection() -> str:
    """[Card Selection] Confirm the current card selection.

    These screens have two steps. With a preview showing, this applies the selection.
    Without one, it presses the screen's own confirm, which usually just opens the
    preview - so a screen may need two calls; the message says which step happened.

    Errors instead of silently doing nothing when the count does not match the screen's
    min/max. Not needed for choose-a-card screens where picking is immediate.
    """
    try:
        return await _post({"action": "confirm_selection"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def deck_cancel_selection(
    expected_selection_id: str | None = None, expected_pickup_input: str | None = None
) -> str:
    """[Card Selection] Cancel the current card selection.

    If a preview is showing, goes back to the selection grid AND clears the selection -
    this is the way out of a preview that was opened with the wrong cards.
    For choose-a-card screens, clicks the skip button (if available).
    Otherwise, closes the card selection screen (only if cancellation is allowed).

    Args:
        expected_selection_id: Optional live choose selection ID. When given, only skips that
            visible combat choice and requires an enabled, visible skip button.
        expected_pickup_input: Optional pickup input ID for a ready choice with an enabled, visible skip button.
    """
    try:
        body = {"action": "cancel_selection"}
        if expected_selection_id is not None:
            body["expected_selection_id"] = expected_selection_id
        if expected_pickup_input is not None:
            body["expected_pickup_input"] = expected_pickup_input
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Bundle Selection (state_type: bundle_select)
# ---------------------------------------------------------------------------


@mcp.tool()
async def bundle_select(bundle_index: int) -> str:
    """[Bundle Selection] Open a bundle preview.

    Args:
        bundle_index: 0-based index of the bundle.
    """
    try:
        return await _post({"action": "select_bundle", "index": bundle_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def bundle_confirm_selection() -> str:
    """[Bundle Selection] Confirm the currently previewed bundle."""
    try:
        return await _post({"action": "confirm_bundle_selection"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def bundle_cancel_selection() -> str:
    """[Bundle Selection] Cancel the current bundle preview."""
    try:
        return await _post({"action": "cancel_bundle_selection"})
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Relic Selection (state_type: relic_select)
# ---------------------------------------------------------------------------


@mcp.tool()
async def relic_select(relic_index: int) -> str:
    """[Relic Selection] Select a relic from the relic selection screen.

    Used when the game offers a choice of relics (e.g., boss relic rewards).

    Args:
        relic_index: 0-based index of the relic (as shown in game state).
    """
    try:
        return await _post({"action": "select_relic", "index": relic_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def relic_skip() -> str:
    """[Relic Selection] Skip the relic selection without choosing a relic."""
    try:
        return await _post({"action": "skip_relic_selection"})
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Treasure (state_type: treasure)
# ---------------------------------------------------------------------------


@mcp.tool()
async def treasure_open_chest(expected_treasure_input: str | None = None) -> str:
    """[Treasure] Open the current treasure chest when treasure.can_open is true.

    Args:
        expected_treasure_input: Optional treasure.input_id from the closed chest.
    """
    try:
        body = {"action": "open_treasure_chest"}
        if expected_treasure_input is not None:
            body["expected_treasure_input"] = expected_treasure_input
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def treasure_claim_relic(relic_index: int, expected_treasure_input: str | None = None) -> str:
    """[Treasure] Choose a relic from the treasure chest.

    Read state again after submission to check the award and next input.

    Args:
        relic_index: The index shown on the current treasure.relics row.
        expected_treasure_input: Optional treasure.input_id from the current offer.
    """
    try:
        body = {"action": "claim_treasure_relic", "index": relic_index}
        if expected_treasure_input is not None:
            body["expected_treasure_input"] = expected_treasure_input
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


# ---------------------------------------------------------------------------
# Crystal Sphere (state_type: crystal_sphere)
# ---------------------------------------------------------------------------


@mcp.tool()
async def crystal_sphere_set_tool(tool: str, expected_crystal_sphere_input: str | None = None) -> str:
    """[Crystal Sphere] Switch the active divination tool.

    Args:
        tool: Either "big" or "small".
        expected_crystal_sphere_input: Live crystal_sphere.input_id to match before pressing.
    """
    try:
        body = {"action": "crystal_sphere_set_tool", "tool": tool}
        if expected_crystal_sphere_input is not None:
            body["expected_crystal_sphere_input"] = expected_crystal_sphere_input
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def crystal_sphere_click_cell(x: int, y: int, expected_crystal_sphere_input: str | None = None) -> str:
    """[Crystal Sphere] Click a hidden cell on the Crystal Sphere grid.

    Args:
        x: Cell x-coordinate.
        y: Cell y-coordinate.
        expected_crystal_sphere_input: Live crystal_sphere.input_id to match before pressing.
    """
    try:
        body = {"action": "crystal_sphere_click_cell", "x": x, "y": y}
        if expected_crystal_sphere_input is not None:
            body["expected_crystal_sphere_input"] = expected_crystal_sphere_input
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def crystal_sphere_proceed(expected_crystal_sphere_input: str | None = None) -> str:
    """[Crystal Sphere] Leave the sphere when can_proceed is true.

    Args:
        expected_crystal_sphere_input: Live crystal_sphere.input_id to match before pressing.
    """
    try:
        body = {"action": "crystal_sphere_proceed"}
        if expected_crystal_sphere_input is not None:
            body["expected_crystal_sphere_input"] = expected_crystal_sphere_input
        return await _post(body)
    except Exception as e:
        return _handle_error(e)


# ===========================================================================
# MULTIPLAYER tools — all route through /api/v1/multiplayer
# ===========================================================================


@mcp.tool()
async def mp_get_game_state(format: str = "markdown") -> str:
    """[Multiplayer] Get the current multiplayer game state.

    Returns a summary of all players (HP, gold, alive status) plus full
    detail for the local player (relics, potions, deck, etc.), along with
    multiplayer-specific data: map votes, event votes, treasure bids,
    end-turn ready status. Only works during a multiplayer run.

    Args:
        format: "markdown" for human-readable output, "json" for structured data.
    """
    try:
        return await _mp_get({"format": format})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_combat_play_card(card_index: int, target: str | None = None) -> str:
    """[Multiplayer Combat] Play a card from the local player's hand.

    Same as singleplayer combat_play_card but routed through the multiplayer
    endpoint for sync safety.

    Args:
        card_index: Index of the card in hand (0-based).
        target: Entity ID of the target enemy (e.g. "JAW_WORM_0"). Required for single-target cards.
    """
    body: dict = {"action": "play_card", "card_index": card_index}
    if target is not None:
        body["target"] = target
    try:
        return await _mp_post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_combat_end_turn() -> str:
    """[Multiplayer Combat] Submit end-turn vote.

    In multiplayer, ending the turn is a VOTE — the turn only ends when ALL
    players have submitted. Use mp_combat_undo_end_turn() to retract.
    """
    try:
        return await _mp_post({"action": "end_turn"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_combat_undo_end_turn() -> str:
    """[Multiplayer Combat] Retract end-turn vote.

    If you submitted end turn but want to play more cards, use this to undo.
    Only works if other players haven't all committed yet.
    """
    try:
        return await _mp_post({"action": "undo_end_turn"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_use_potion(slot: int, target: str | None = None, expected_potion_id: str | None = None) -> str:
    """[Multiplayer] Use a potion from the local player's potion slots.

    Args:
        slot: Potion slot index (as shown in game state).
        target: Entity ID of the target enemy. Required for enemy-targeted potions.
            With expected_potion_id: one of the row's valid_target_entity_ids
            (a player is "player:<player_id>").
        expected_potion_id: The potion id read in that slot; checked again (slot, can-use-now,
            target) right before the potion is used, and a mismatch uses nothing.
    """
    body: dict = {"action": "use_potion", "slot": slot}
    if target is not None:
        body["target"] = target
    if expected_potion_id is not None:
        body["expected_potion_id"] = expected_potion_id
    try:
        return await _mp_post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_discard_potion(slot: int) -> str:
    """[Multiplayer] Discard a potion from the local player's potion slots to free up space.

    Args:
        slot: Potion slot index to discard (as shown in game state).
    """
    try:
        return await _mp_post({"action": "discard_potion", "slot": slot})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_map_vote(node_index: int) -> str:
    """[Multiplayer Map] Vote for a map node to travel to.

    In multiplayer, map selection is a vote — travel happens when all players
    agree. Re-voting for the same node sends a ping to other players.

    Args:
        node_index: 0-based index of the node from the next_options list.
    """
    try:
        return await _mp_post({"action": "choose_map_node", "index": node_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_event_choose_option(option_index: int) -> str:
    """[Multiplayer Event] Choose or vote for an event option.

    For shared events: this is a vote (resolves when all players vote).
    For individual events: immediate choice, same as singleplayer.

    Args:
        option_index: 0-based index of the option from the event state.
    """
    try:
        return await _mp_post({"action": "choose_event_option", "index": option_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_event_advance_dialogue() -> str:
    """[Multiplayer Event] Advance ancient event dialogue."""
    try:
        return await _mp_post({"action": "advance_dialogue"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_rest_choose_option(option_index: int) -> str:
    """[Multiplayer Rest Site] Choose a rest site option (rest, smith, etc.).

    Per-player choice — no voting needed.

    Args:
        option_index: 0-based index of the option.
    """
    try:
        return await _mp_post({"action": "choose_rest_option", "index": option_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_shop_purchase(item_index: int) -> str:
    """[Multiplayer Shop] Purchase an item from the shop.

    Per-player inventory — no voting needed.

    Args:
        item_index: 0-based index of the item.
    """
    try:
        return await _mp_post({"action": "shop_purchase", "index": item_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_rewards_claim(reward_index: int) -> str:
    """[Multiplayer Rewards] Claim a reward from the post-combat rewards screen.

    Args:
        reward_index: 0-based index of the reward.
    """
    try:
        return await _mp_post({"action": "claim_reward", "index": reward_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_rewards_pick_card(card_index: int) -> str:
    """[Multiplayer Rewards] Select a card from the card reward screen.

    Args:
        card_index: 0-based index of the card to add to the deck.
    """
    try:
        return await _mp_post({"action": "select_card_reward", "card_index": card_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_rewards_skip_card() -> str:
    """[Multiplayer Rewards] Skip the card reward."""
    try:
        return await _mp_post({"action": "skip_card_reward"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_proceed_to_map(expected_treasure_input: str | None = None) -> str:
    """[Multiplayer] Proceed from the current screen to the map.

    Works from: rewards screen, rest site, shop, treasure.

    Args:
        expected_treasure_input: Live treasure.input_id for normal exit. Omit for manual Skip.
    """
    try:
        body = {"action": "proceed"}
        if expected_treasure_input is not None:
            body["expected_treasure_input"] = expected_treasure_input
        return await _mp_post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_deck_select_card(
    card_index: int, expected_uid: str | None = None, expected_selection_id: str | None = None,
    expected_pickup_input: str | None = None,
) -> str:
    """[Multiplayer Card Selection] Select or deselect a card in the card selection screen.

    Args:
        card_index: 0-based index of the card.
        expected_uid: Optional candidate UID. Required with expected_selection_id.
        expected_selection_id: Optional live choose selection ID. Requires a matching visible combat choice.
        expected_pickup_input: Optional input ID for a ready pickup choice. Pass it as the only guard.
    """
    try:
        body = {"action": "select_card", "index": card_index}
        if expected_uid is not None:
            body["expected_uid"] = expected_uid
        if expected_selection_id is not None:
            body["expected_selection_id"] = expected_selection_id
        if expected_pickup_input is not None:
            body["expected_pickup_input"] = expected_pickup_input
        return await _mp_post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_deck_confirm_selection() -> str:
    """[Multiplayer Card Selection] Confirm the current card selection."""
    try:
        return await _mp_post({"action": "confirm_selection"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_deck_cancel_selection(
    expected_selection_id: str | None = None, expected_pickup_input: str | None = None
) -> str:
    """[Multiplayer Card Selection] Cancel the current card selection.

    Args:
        expected_selection_id: Optional live choose selection ID. When given, only skips that
            visible combat choice and requires an enabled, visible skip button.
        expected_pickup_input: Optional pickup input ID for a ready choice with an enabled, visible skip button.
    """
    try:
        body = {"action": "cancel_selection"}
        if expected_selection_id is not None:
            body["expected_selection_id"] = expected_selection_id
        if expected_pickup_input is not None:
            body["expected_pickup_input"] = expected_pickup_input
        return await _mp_post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_bundle_select(bundle_index: int) -> str:
    """[Multiplayer Bundle Selection] Open a bundle preview.

    Args:
        bundle_index: 0-based index of the bundle.
    """
    try:
        return await _mp_post({"action": "select_bundle", "index": bundle_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_bundle_confirm_selection() -> str:
    """[Multiplayer Bundle Selection] Confirm the currently previewed bundle."""
    try:
        return await _mp_post({"action": "confirm_bundle_selection"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_bundle_cancel_selection() -> str:
    """[Multiplayer Bundle Selection] Cancel the current bundle preview."""
    try:
        return await _mp_post({"action": "cancel_bundle_selection"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_combat_select_card(card_index: int) -> str:
    """[Multiplayer Combat Selection] Select a card from hand during in-combat card selection.

    Args:
        card_index: 0-based index of the card in the selectable hand cards.
    """
    try:
        return await _mp_post({"action": "combat_select_card", "card_index": card_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_combat_confirm_selection() -> str:
    """[Multiplayer Combat Selection] Confirm the in-combat card selection."""
    try:
        return await _mp_post({"action": "combat_confirm_selection"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_relic_select(relic_index: int) -> str:
    """[Multiplayer Relic Selection] Select a relic (boss relic rewards).

    Args:
        relic_index: 0-based index of the relic.
    """
    try:
        return await _mp_post({"action": "select_relic", "index": relic_index})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_relic_skip() -> str:
    """[Multiplayer Relic Selection] Skip the relic selection."""
    try:
        return await _mp_post({"action": "skip_relic_selection"})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_treasure_open_chest(expected_treasure_input: str | None = None) -> str:
    """[Multiplayer Treasure] Open the current treasure chest when treasure.can_open is true.

    Args:
        expected_treasure_input: Optional treasure.input_id from the closed chest.
    """
    try:
        body = {"action": "open_treasure_chest"}
        if expected_treasure_input is not None:
            body["expected_treasure_input"] = expected_treasure_input
        return await _mp_post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_treasure_claim_relic(relic_index: int, expected_treasure_input: str | None = None) -> str:
    """[Multiplayer Treasure] Bid on a relic from the treasure chest.

    Read state again after submission to check the award and next input.

    Args:
        relic_index: The index shown on the current treasure.relics row.
        expected_treasure_input: Optional treasure.input_id from the current offer.
    """
    try:
        body = {"action": "claim_treasure_relic", "index": relic_index}
        if expected_treasure_input is not None:
            body["expected_treasure_input"] = expected_treasure_input
        return await _mp_post(body)
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_crystal_sphere_set_tool(tool: str) -> str:
    """[Multiplayer Crystal Sphere] Switch the active divination tool.

    Args:
        tool: Either "big" or "small".
    """
    try:
        return await _mp_post({"action": "crystal_sphere_set_tool", "tool": tool})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_crystal_sphere_click_cell(x: int, y: int) -> str:
    """[Multiplayer Crystal Sphere] Click a hidden cell on the Crystal Sphere grid.

    Args:
        x: Cell x-coordinate.
        y: Cell y-coordinate.
    """
    try:
        return await _mp_post({"action": "crystal_sphere_click_cell", "x": x, "y": y})
    except Exception as e:
        return _handle_error(e)


@mcp.tool()
async def mp_crystal_sphere_proceed() -> str:
    """[Multiplayer Crystal Sphere] Continue after the Crystal Sphere minigame finishes."""
    try:
        return await _mp_post({"action": "crystal_sphere_proceed"})
    except Exception as e:
        return _handle_error(e)


def main():
    parser = argparse.ArgumentParser(description="STS2 MCP Server")
    parser.add_argument("--port", type=int, default=15526, help="Game HTTP server port")
    parser.add_argument("--host", type=str, default="localhost", help="Game HTTP server host")
    parser.add_argument("--no-trust-env", action="store_true", help="Ignore HTTP_PROXY/HTTPS_PROXY environment variables")
    args = parser.parse_args()

    global _base_url, _trust_env
    _base_url = f"http://{args.host}:{args.port}"
    _trust_env = not args.no_trust_env

    # Eagerly initialize the shared httpx client so the first request is fast
    _get_client()

    mcp.run(transport="stdio")


if __name__ == "__main__":
    main()
