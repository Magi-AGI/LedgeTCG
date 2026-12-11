using System.Collections.Generic;
using System.Text;
using Magi.LedgeTCG.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Magi.LedgeTCG.Demo
{
    /// v10 (CP025): the reversible demo layouts behind keys 0-2.
    public enum LedgeDemoLayout
    {
        /// All four cards on their front rows — the normal demo.
        Normal = 0,
        /// All four one row back: both relative fronts move with them.
        EqualRetreat = 1,
        /// Ashfang Brute one row ahead of Cinderlink: the Brute screens it.
        ScreenedBrute = 2,
    }

    /// The minimal playable Fight demo (M3.3 hot-seat slice).
    ///
    /// Seeds one Scale-3 Execution-step encounter with three REAL imported
    /// cards, draws a text HUD, and routes exactly three keys:
    ///
    ///   F     open / refresh the legal-target list      (never mutates)
    ///   Tab   cycle the highlighted target, wrapping    (never mutates)
    ///   Enter confirm the Fight against the highlight   (the only mutation)
    ///
    /// Selection is strictly separated from confirmation: F and Tab are pure
    /// queries, so a player can look at every option and change their mind
    /// without having spent anything. Only Enter submits.
    ///
    /// NO RULE LIVES HERE. The candidate list comes from
    /// LedgeMatchController.GetFightTargets, the suggestion from
    /// TryGetDefaultFightTarget, and execution goes through
    /// LedgeMatchController.TryFight(attacker, target) — so range, allegiance,
    /// colour ranking, the Down cost and threshold destruction keep exactly
    /// one implementation. This component only chooses WHICH listed target to
    /// submit and how to describe what happened.
    ///
    /// Demo-only by construction: it lives on the same GameObject as the
    /// controller, builds its scenario in Awake (before the controller's Start
    /// calls Initialize), and does nothing at all when EnableDemo is false —
    /// which restores the scene's previous behaviour exactly.
    [RequireComponent(typeof(LedgeMatchController))]
    public sealed class LedgeFightDemo : MonoBehaviour
    {
        // ---- Board layout (the approved demo encounter) ----
        //
        // 7 ROWS IS CANONICAL (Magi Archive card `Board_Layout`: "Each player
        // has a 7-row zone", "Players deploy from the back forward").
        // 7 COLUMNS IS A PLAYTEST CHOICE: an exhaustive search of the primary
        // sources found NO statement of board WIDTH anywhere, so this follows
        // Lake's own "7x7" phrasing. 6 wide x 7 rows = 42 is the one-line
        // alternative if he prefers that number.
        //
        // NOTE on the remembered 7/6/7/6/7 stagger: that totals 46, not 42,
        // and a per-row variable length is not representable here —
        // LedgeHexGrid is strictly rectangular (`spaces[width * height]`,
        // `SpaceId = row * Width + column`). It does not need to be: the
        // odd-r offset layout in LedgeHexLayout already shifts odd rows by
        // half a hex, so a rectangular 7-wide grid RENDERS as the staggered
        // brick board. A true jagged topology would be a grid rewrite.
        public const int ZoneWidth = 7;
        public const int ZoneHeight = 7;

        /// Alice's attacker: front-row (the seam row) centre column.
        ///
        /// Derived from the grid rather than written as a literal, because
        /// the front row IS `Grid.Height - 1` (LedgeGameState.NeighborsOf) and
        /// the old hardcoded (0,7)/(0,6)/(1,7) silently stopped being
        /// front-row spaces the moment the zone grew: on a 7x7 grid space 7 is
        /// (col 0, row 1), deep in the back and adjacent to no enemy at all.
        ///
        /// Centre column so the attacker has local neighbours on BOTH sides
        /// plus the cross-zone join, which is what makes the Fight demo show
        /// real choices.
        private const int FrontRow = ZoneHeight - 1;
        private const int AttackerColumn = ZoneWidth / 2;

        private static int SpaceIdAt(int column, int row) => row * ZoneWidth + column;

        /// Alice's attacker, on her own front row. OUR card.
        public static readonly LedgePosition AttackerPosition =
            new(0, SpaceIdAt(AttackerColumn, FrontRow));

        /// OUR OWN ally, one column over on our own front row (v6).
        ///
        /// v5 seated BOB here — a card owned by player 1 sitting inside
        /// player 0's zone. That was a genuine engine-state inconsistency,
        /// not a label bug: LedgeSeatAudit recorded
        /// `ownerIndex=1 seatedZone=0 zoneOwnerIndex=0
        /// OWNER_ZONE_CONSISTENT=False`, and the matcher duly listed it as a
        /// legal enemy target sitting on our own board. Lake read that as
        /// confused targeting because it WAS confused targeting.
        ///
        /// The card is now ours, left in the same seat. It therefore reads as
        /// ours and the matcher refuses it with AlliedSpace, which is the
        /// behaviour the ally rule has always specified.
        ///
        /// v9 (CP024): the v6 note that "a front-row attacker reaches EXACTLY
        /// ONE space per other zone" described the old same-column seam rule.
        /// Lake superseded it for targeting, so both of Bob's front-row cards
        /// are now in reach of BOTH of ours (LedgeFightReach) — with no card
        /// re-seated and no adjacency faked to get there.
        public static readonly LedgePosition OwnAllyPosition =
            new(0, SpaceIdAt(AttackerColumn + 1, FrontRow));

        /// Bob's card across the front line, in our attacker's own column.
        /// A legal Fight target — and since v9 TIED with OffSeamEnemyPosition
        /// (both enemies, both Rha + Dau), first only by board order.
        public static readonly LedgePosition SeamEnemyPosition =
            new(1, SpaceIdAt(AttackerColumn, FrontRow));

        /// Bob's second card, one column over on Bob's front row (v6).
        ///
        /// Until v8 this was the "out of reach" enemy (the seam join is
        /// same-column only). v9 (CP024, Lake): the column restriction does
        /// not apply to targeting, so it is now an EQUALLY legal target —
        /// tied with SeamEnemyPosition on every preference, and presented as
        /// tied. The name is kept so every test and smoke still points at the
        /// same seat; "off-seam" now only means "not in our column".
        public static readonly LedgePosition OffSeamEnemyPosition =
            new(1, SpaceIdAt(AttackerColumn + 1, FrontRow));

        public const int DemoEncounterScale = 3;

        // ---- v10 (CP025): reversible demo layouts ----

        /// Where the four demo cards stand for one layout.
        public readonly struct Seats
        {
            public readonly LedgePosition Ember, Sentinel, Cinderlink, Brute;
            public Seats(LedgePosition ember, LedgePosition sentinel, LedgePosition cinderlink, LedgePosition brute)
            {
                Ember = ember; Sentinel = sentinel; Cinderlink = cinderlink; Brute = brute;
            }
        }

        /// The normal demo board: all four on their front rows (as v9).
        public static readonly Seats NormalSeats = new(
            AttackerPosition, OwnAllyPosition, SeamEnemyPosition, OffSeamEnemyPosition);

        /// EQUAL RETREAT: all four cards one row back. Each side's RELATIVE
        /// front moves with its cards, so everyone is still front line and
        /// still in range of each other (Lake's "relative front is the same").
        public static readonly Seats EqualRetreatSeats = new(
            new LedgePosition(0, SpaceIdAt(AttackerColumn, FrontRow - 1)),
            new LedgePosition(0, SpaceIdAt(AttackerColumn + 1, FrontRow - 1)),
            new LedgePosition(1, SpaceIdAt(AttackerColumn, FrontRow - 1)),
            new LedgePosition(1, SpaceIdAt(AttackerColumn + 1, FrontRow - 1)));

        /// SCREENED BRUTE: Ashfang Brute stays on Bob's front row and
        /// Cinderlink stands one row behind it — the Brute screens it, so a
        /// range-1 card reaches only the Brute (range 2 reaches both).
        public static readonly Seats ScreenedBruteSeats = new(
            AttackerPosition, OwnAllyPosition,
            new LedgePosition(1, SpaceIdAt(AttackerColumn, FrontRow - 1)),
            OffSeamEnemyPosition);

        public static Seats SeatsFor(LedgeDemoLayout layout)
        {
            switch (layout)
            {
                case LedgeDemoLayout.EqualRetreat: return EqualRetreatSeats;
                case LedgeDemoLayout.ScreenedBrute: return ScreenedBruteSeats;
                default: return NormalSeats;
            }
        }

        public static string LayoutWords(LedgeDemoLayout layout)
        {
            switch (layout)
            {
                case LedgeDemoLayout.EqualRetreat:
                    return "EQUAL RETREAT — all four one row back; both front lines moved, still in range";
                case LedgeDemoLayout.ScreenedBrute:
                    return "SCREENED BRUTE — Ashfang Brute one row ahead of Cinderlink";
                default:
                    return "NORMAL — all four on their front rows";
            }
        }

        public const string LayoutHint =
            "0 = normal board   1 = equal retreat   2 = screened Brute   3 = selected card range 1 <-> 2";

        private const string ResourceRoot = "Ledge/Cards/";
        public const string AttackerResource =
            ResourceRoot + "Games_The_Ledge_Ledge_Card_Game_Card_Ember_Recruit";
        public const string OwnAllyResource =
            ResourceRoot + "Games_The_Ledge_Ledge_Card_Game_Card_Ashward_Sentinel";
        public const string SeamEnemyResource =
            ResourceRoot + "Games_The_Ledge_Ledge_Card_Game_Card_Cinderlink";
        public const string OffSeamEnemyResource =
            ResourceRoot + "Games_The_Ledge_Ledge_Card_Game_Card_Ashfang_Brute";

        public const string ControlHint =
            "F = show Fight targets   Tab = next target   Enter = confirm Fight";

        /// Shown under the control hint so the player is not left guessing why
        /// the controller's old hot-seat shortcuts no longer respond.
        ///
        /// COLLAPSED BY DEFAULT (v4): this is reference trivia, not something
        /// a player needs on screen while reading the board, so it only
        /// appears in the expanded help.
        public const string DisabledKeysHint =
            "(demo installed: the controller's Space/P/L/D shortcuts are OFF; W/A/S/D pan the camera)";

        /// The one-line cue for the help toggle itself, always visible.
        ///
        /// H, not Escape/Tab/F/Enter (all taken — Escape is cancel-then-quit)
        /// and emphatically not Space/P/L/D, which are deliberately disabled
        /// because D and L would throw KeyNotFoundException out of Update.
        public const string HelpToggleHint = "H = help / details";

        [Header("Demo")]
        [Tooltip("Master switch. False leaves the scene exactly as it was before the demo existed: "
                 + "no scenario is seeded, no HUD is built, and F/Tab/Enter do nothing.")]
        public bool EnableDemo = true;

        [Tooltip("Builds the text HUD in the Game view. Off = console/state only. "
                 + "Runtime-togglable: changing this during play creates or destroys the HUD.")]
        public bool ShowHud = true;

        [Tooltip("Expanded help / detail block. OFF by default so the board stays readable; "
                 + "the player toggles it with H. Outcome, refusal and unavailable-reason "
                 + "messages are shown either way.")]
        public bool ShowHelp = false;

        private LedgeMatchController controller;
        private LedgeFightDemoHud hud;

        /// Tracks the ShowHud value the HUD was last built/destroyed for, so
        /// Update can honour a runtime change.
        ///
        /// v3 read ShowHud ONCE in Start, so the only switch for a HUD
        /// covering the board was an inspector bool baked into Match.unity by
        /// LedgeFightDemoSceneSetup — i.e. not togglable by a player at all.
        private bool hudBuiltFor;

        private readonly List<LedgeFightCandidate> candidates = new();
        private readonly StringBuilder sb = new();

        /// The non-persistent card copies and the generated scenario, tracked
        /// so they are destroyed with the component rather than leaking a
        /// ScriptableObject per play session.
        private readonly List<ScriptableObject> runtimeCards = new();
        private LedgeScenario runtimeScenario;

        // v10: the four imported cards, loaded once and re-seated per layout.
        private LedgeCard cardEmber, cardSentinel, cardCinderlink, cardBrute;

        /// v10: the layout currently on the board.
        public LedgeDemoLayout Layout { get; private set; } = LedgeDemoLayout.Normal;
        private string layoutLine = string.Empty;

        private LedgeCardId attackerId;
        private bool attackerResolved;
        private bool selectionOpen;
        private int highlightIndex;
        private string outcomeLine = string.Empty;
        private string rejectionLine = string.Empty;
        private string unavailableReason = string.Empty;

        // ---- Read-only surface for tests and tooling ----

        public LedgeMatchController Controller => controller;
        public LedgeFightDemoHud Hud => hud;
        public string HudText => hud != null ? hud.Text : string.Empty;

        /// True once the three imported cards loaded and the attacker was
        /// found on the grid. False means the demo degraded gracefully — see
        /// UnavailableReason — rather than throwing.
        public bool DemoReady => attackerResolved && string.IsNullOrEmpty(unavailableReason);
        public string UnavailableReason => unavailableReason;

        public LedgeCardId AttackerId => attackerId;
        public bool IsSelectionOpen => selectionOpen;
        public int HighlightedIndex => highlightIndex;

        /// The snapshot the HUD is currently drawing. Refreshed by F, by a
        /// confirmed Fight, and never narrowed relative to GetFightTargets.
        public IReadOnlyList<LedgeFightCandidate> Candidates => candidates;

        public bool TryGetHighlightedTarget(out LedgePosition target)
        {
            if (!selectionOpen || candidates.Count == 0
                || highlightIndex < 0 || highlightIndex >= candidates.Count)
            {
                target = default;
                return false;
            }
            target = candidates[highlightIndex].Position;
            return true;
        }

        /// The engine's suggestion, asked of the engine every time rather than
        /// remembered, so the HUD can never show a stale default.
        public bool TryGetSuggestedTarget(out LedgePosition target)
        {
            target = default;
            if (controller == null || !attackerResolved) return false;
            return controller.TryGetDefaultFightTarget(attackerId, out target);
        }

        // ---- Lifecycle ----

        /// Awake, not Start: the scenario must be assigned before
        /// LedgeMatchController.Start calls Initialize, and Unity runs every
        /// Awake before any Start.
        private void Awake()
        {
            controller = GetComponent<LedgeMatchController>();
            if (!EnableDemo) return;

            var scenario = BuildScenario();
            if (scenario == null) return; // unavailableReason already set
            runtimeScenario = scenario;
            controller.Scenario = scenario;

            // The demo encounter is now installed, so take the controller's own
            // dev keys out of the loop. They are actively unsafe against THIS
            // board rather than merely redundant:
            //
            //   L / D -> LedgeMatchController.CoreOf(active) -> an unguarded
            //            playerCoreIds[playerIndex] index. The demo seats no
            //            core on either player (so CheckWinCondition cannot end
            //            the match mid-Fight), which leaves that dictionary
            //            empty: pressing D — the key right next to F — would
            //            throw KeyNotFoundException out of Update.
            //   Space -> LedgePassAction behind the demo's back, moving
            //            TurnStep out of Execution or handing the turn to Bob,
            //            after which every listed Fight is silently unpayable.
            //
            // Only done on the installed path: with EnableDemo false this line
            // never runs, so switching the demo off restores the scene's
            // previous behaviour — including Space/P/L/D — exactly.
            controller.EnableInput = false;
        }

        /// EDIT-MODE CAPTURE SEAM ONLY — never called by the shipped player.
        ///
        /// Edit mode runs neither Awake nor Start, so an offscreen capture of
        /// this scene would otherwise see a board that NO player ever sees:
        /// with Scenario still null, LedgeMatchController.Initialize() falls
        /// through to BuildDefault(), seats no attacker, and every
        /// interaction state collapses back to idle — which would make the
        /// screenshots silently lie.
        ///
        /// Replays the two lifecycle bodies in their real order. Awake's work
        /// MUST precede Initialize, because Initialize is one-shot
        /// (`if (state != null) return;`): assigning Scenario afterwards is
        /// ignored. Safe to call twice.
        public void EditorBootstrapForCapture()
        {
            if (controller == null) controller = GetComponent<LedgeMatchController>();
            if (!EnableDemo) return;

            // --- Awake ---
            if (runtimeScenario == null)
            {
                var scenario = BuildScenario();
                if (scenario == null) return; // unavailableReason already set
                runtimeScenario = scenario;
                controller.Scenario = scenario;
                // Same reason as Awake: the demo seats no core, so the
                // controller's L/D dev keys would throw out of Update.
                controller.EnableInput = false;
            }

            // --- Start ---
            controller.Initialize();
            ResolveAttacker();
            if (ShowHud)
            {
                if (hud == null) hud = gameObject.AddComponent<LedgeFightDemoHud>();
                hud.Build();
            }
            hudBuiltFor = ShowHud;
            RefreshHud();
        }

        private void Start()
        {
            if (!EnableDemo) return;

            // Idempotent, and order-independent: whichever of the two Start
            // methods runs first, the state exists by the time we read it.
            controller.Initialize();
            ResolveAttacker();

            if (ShowHud)
            {
                hud = gameObject.AddComponent<LedgeFightDemoHud>();
                hud.Build();
            }
            hudBuiltFor = ShowHud;
            RefreshHud();
        }

        /// Creates or destroys the HUD to match ShowHud. Called every frame so
        /// a runtime flip (inspector, test, or a future key) actually takes
        /// effect instead of being read once at Start.
        private void SyncHudToShowHud()
        {
            if (ShowHud == hudBuiltFor) return;
            hudBuiltFor = ShowHud;
            if (ShowHud)
            {
                if (hud == null)
                {
                    hud = gameObject.AddComponent<LedgeFightDemoHud>();
                    hud.Build();
                }
                return;
            }
            if (hud != null)
            {
                Destroy(hud);
                hud = null;
            }
        }

        /// H. Expands or collapses the detail block. A pure view toggle:
        /// it mutates no game state, so it is always safe to press.
        public void ToggleHelp() => ShowHelp = !ShowHelp;

        private LedgeScenario BuildScenario() => BuildScenario(LedgeDemoLayout.Normal);

        private LedgeScenario BuildScenario(LedgeDemoLayout layout)
        {
            if (cardEmber == null) cardEmber = LoadCard(AttackerResource);
            if (cardSentinel == null) cardSentinel = LoadCard(OwnAllyResource);
            if (cardCinderlink == null) cardCinderlink = LoadCard(SeamEnemyResource);
            if (cardBrute == null) cardBrute = LoadCard(OffSeamEnemyResource);
            var attacker = cardEmber;
            var ownAlly = cardSentinel;
            var seamEnemy = cardCinderlink;
            var offSeamEnemy = cardBrute;

            if (attacker == null || ownAlly == null || seamEnemy == null || offSeamEnemy == null)
            {
                // The imported card cache is gitignored, so a fresh clone can
                // legitimately lack it. Degrade to a clear message instead of
                // throwing, and leave controller.Scenario untouched so the
                // scene still boots its default board.
                unavailableReason =
                    "Fight demo unavailable: the imported card assets under "
                    + "Assets/_Project/Resources/Ledge/Cards/ are missing "
                    + "(Ember Recruit / Ashward Sentinel / Cinderlink / Ashfang Brute). "
                    + "Run the wiki importer to populate the cache.";
                Debug.LogWarning(unavailableReason);
                return null;
            }

            var scenario = ScriptableObject.CreateInstance<LedgeScenario>();
            scenario.displayName = "Fight Demo";
            scenario.description = "Fight demo, layout: " + LayoutWords(layout);
            scenario.startingTurnNumber = 1;
            scenario.startingTurnStep = LedgeTurnStep.Execution;
            scenario.startingActivePlayer = 0;
            scenario.zoneWidth = ZoneWidth;
            scenario.zoneHeight = ZoneHeight;
            scenario.encounterScale = DemoEncounterScale;

            // No coreCard on either player: with nobody opted in,
            // LedgeRules.CheckWinCondition stamps no winner, so the demo
            // cannot end itself mid-Fight.
            scenario.players.Add(new LedgeScenario.PlayerConfig { displayName = "Alice" });
            scenario.players.Add(new LedgeScenario.PlayerConfig { displayName = "Bob" });

            // Every card is seated in ITS OWN CONTROLLER'S zone (v6). That is
            // not a rule encoded here — allegiance is still owner-vs-owner in
            // LedgeAllegiance, and nothing reads the zone to decide sides —
            // it is simply an authored board that does not contradict itself.
            // LedgeScenarioBuilder.Apply now guards this for every scenario.
            var seats = SeatsFor(layout);
            Seat(scenario, attacker, 0, seats.Ember);
            Seat(scenario, ownAlly, 0, seats.Sentinel);
            Seat(scenario, seamEnemy, 1, seats.Cinderlink);
            Seat(scenario, offSeamEnemy, 1, seats.Brute);
            return scenario;
        }

        /// Loads an imported card and returns a NON-PERSISTENT runtime copy
        /// whose bakedHtml is narrowed to the card FACE.
        ///
        /// The copy exists because Resources.Load hands back the real asset
        /// and the demo must not write to an asset on disk.
        ///
        /// The narrowing replaces what used to be an outright strip. An
        /// imported card's bakedHtml is the whole rendered wiki page: the
        /// style block, the .lg-card face, then the page's accordion chrome.
        /// Only that chrome carries the &lt;h2&gt; and &lt;button&gt; tags
        /// HtmlSubsetParser rejects; inside .lg-card every tag is already on
        /// the allow-list. So LedgeCardFaceHtml.ExtractCardFragment hands
        /// LedgeCardView.Build exactly the subtree LedgeCardFaceRenderer was
        /// written for, and the parser stays as strict as it was — no tag was
        /// added to it for this.
        ///
        /// Blank stays the fallback. If extraction finds no .lg-card, or
        /// anything throws, the field is emptied and the view falls back to
        /// its TMP name label, exactly as before: the demo can still boot.
        /// Nothing the rules engine or HUD reads (displayName, light, dark,
        /// colors) depends on this field either way.
        private LedgeCard LoadCard(string resourcePath)
        {
            var asset = Resources.Load<LedgeCard>(resourcePath);
            if (asset == null) return null;
            var copy = Instantiate(asset);
            copy.name = asset.name;
            copy.bakedHtml = NarrowToCardFace(asset.bakedHtml, copy.name);
            runtimeCards.Add(copy);
            return copy;
        }

        /// The .lg-card fragment of `bakedHtml`, or string.Empty when it
        /// cannot be extracted. Never propagates an exception: a card face is
        /// cosmetic, and losing one must not stop the demo from booting.
        private static string NarrowToCardFace(string bakedHtml, string cardName)
        {
            try
            {
                var fragment = LedgeCardFaceHtml.ExtractCardFragment(bakedHtml);
                if (!string.IsNullOrEmpty(fragment)) return fragment;
                Debug.LogWarning($"[LedgeFightDemo] '{cardName}' has no .lg-card "
                                 + "fragment; falling back to the name label.");
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[LedgeFightDemo] '{cardName}' face extraction failed "
                                 + $"({ex.GetType().Name}: {ex.Message}); "
                                 + "falling back to the name label.");
            }
            return string.Empty;
        }

        private static void Seat(
            LedgeScenario scenario, LedgeCard card, int ownerIndex, LedgePosition pos)
        {
            scenario.prePlaced.Add(new LedgeScenario.PrePlacedCard
            {
                card = card,
                ownerIndex = ownerIndex,
                zoneId = pos.ZoneId,
                spaceId = pos.SpaceId,
                // Standing: the top of the Down ladder, so the attacker has
                // three Fights of cost available before it falls unconscious.
                orientation = LedgeOrientation.FaceUpUpright,
            });
        }

        private void ResolveAttacker()
        {
            attackerResolved = false;
            var state = controller.State;
            if (state == null) return;
            // Resolve by board position rather than by assuming the
            // bootstrapper's id numbering.
            var seat = SeatsFor(Layout).Ember;
            var space = state.GetSpaceAt(seat);
            if (space.Cards.IsEmpty)
            {
                if (string.IsNullOrEmpty(unavailableReason))
                    unavailableReason =
                        $"Fight demo unavailable: no attacker seated at {seat}.";
                return;
            }
            attackerId = space.Cards.Top;
            attackerResolved = true;
        }

        // ---- Input: exactly three keys ----

        private void Update()
        {
            if (!EnableDemo) return;
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame) RequestQuit();
                else if (kb.hKey.wasPressedThisFrame) ToggleHelp();
                else if (kb.fKey.wasPressedThisFrame) OpenOrRefreshTargets();
                else if (kb.tabKey.wasPressedThisFrame) CycleHighlight();
                else if (kb.enterKey.wasPressedThisFrame
                         || kb.numpadEnterKey.wasPressedThisFrame) ConfirmHighlighted();
                // v10: the reversible layout selector and the range toggle.
                else if (kb.digit0Key.wasPressedThisFrame || kb.numpad0Key.wasPressedThisFrame)
                    ApplyLayout(LedgeDemoLayout.Normal);
                else if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame)
                    ApplyLayout(LedgeDemoLayout.EqualRetreat);
                else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame)
                    ApplyLayout(LedgeDemoLayout.ScreenedBrute);
                else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame)
                    ToggleSelectedRange();
            }
            SyncHudToShowHud();
            RefreshHud();
        }

        /// v10 DEV CONTROL: rebuilds the board in `layout` — a fresh match,
        /// every card back to Standing with no counters and its free move.
        /// Reversible by design: 0 is just the normal layout again.
        public bool ApplyLayout(LedgeDemoLayout layout)
        {
            if (!EnableDemo || controller == null) return false;
            var scenario = BuildScenario(layout);
            if (scenario == null) return false;

            var previous = runtimeScenario;
            Layout = layout;
            runtimeScenario = scenario;
            controller.Rebuild(scenario);
            if (previous != null && previous != scenario) Destroy(previous);

            selectionOpen = false;
            candidates.Clear();
            highlightIndex = 0;
            outcomeLine = string.Empty;
            rejectionLine = string.Empty;
            ResolveAttacker();
            layoutLine = "Layout: " + LayoutWords(layout) + " (fresh board)";
            var mouse = GetComponent<LedgeMouseDemo>();
            if (mouse != null) mouse.OnBoardRebuilt(layoutLine);
            RefreshHud();
            return true;
        }

        /// v10 DEV CONTROL: key 3 — flips the mouse-selected card's range 1 <-> 2.
        public bool ToggleSelectedRange()
        {
            var mouse = GetComponent<LedgeMouseDemo>();
            if (mouse == null) return false;
            bool done = mouse.ToggleSelectedRange();
            if (selectionOpen) RefreshCandidates();
            return done;
        }

        /// Escape closes a standalone playtest player. Deliberately inert in
        /// the editor and in batchmode: a headless smoke run drives this same
        /// component, and quitting there would truncate its own verification.
        ///
        /// Also inert while the mouse path has something to back out of (v3).
        /// Escape is that path's cancel key — it closes an open context menu,
        /// and with no menu open it clears the current selection. A player
        /// pressing Escape to back out of either must not have the whole
        /// playtest exit underneath them: losing the session is a far worse
        /// outcome than a redundant keypress. With no menu open AND nothing
        /// selected, Escape still quits exactly as before, so the second
        /// Escape always gets you out.
        private void RequestQuit()
        {
            if (Application.isEditor || Application.isBatchMode) return;
            var mouse = GetComponent<LedgeMouseDemo>();
            if (mouse != null && mouse.EnableMouse
                && (mouse.IsMenuOpen || mouse.HasSelection)) return;
            Debug.Log("[LedgeFightDemo] Escape pressed — quitting.");
            Application.Quit();
        }

        /// F. Opens the target list, or re-reads it when already open. A pure
        /// query: it asks the controller for candidates and writes nothing to
        /// the game state, so holding F down costs the player nothing.
        ///
        /// A deliberate F press is also the player's "I have read that" —
        /// it is the one path that clears a standing refusal message.
        public void OpenOrRefreshTargets()
        {
            if (!DemoReady) return;
            rejectionLine = string.Empty;
            RefreshCandidates();
        }

        /// Re-reads the candidate list from the controller WITHOUT touching
        /// rejectionLine.
        ///
        /// Split out from OpenOrRefreshTargets because a refused Fight has to
        /// do both things at once: re-read the list (so the HUD reflects
        /// whatever the engine still allows) and keep the explanation of the
        /// refusal on screen. The old single method cleared the message it had
        /// just been given, so Enter on an unpayable Fight appeared to do
        /// nothing at all and the HUD explained nothing.
        private void RefreshCandidates()
        {
            var previous = selectionOpen && highlightIndex < candidates.Count
                ? (LedgePosition?)candidates[highlightIndex].Position
                : null;

            candidates.Clear();
            var listed = controller.GetFightTargets(attackerId);
            for (int i = 0; i < listed.Count; i++) candidates.Add(listed[i]);

            selectionOpen = true;

            // A refresh keeps the player's choice when it is still legal.
            highlightIndex = 0;
            if (previous.HasValue)
                for (int i = 0; i < candidates.Count; i++)
                    if (candidates[i].Position == previous.Value) { highlightIndex = i; break; }
        }

        /// Tab. Moves the highlight to the next candidate, wrapping. Also a
        /// pure query — changing which option is highlighted is not a move.
        public void CycleHighlight()
        {
            if (!DemoReady) return;
            if (!selectionOpen || candidates.Count == 0)
            {
                rejectionLine = "Nothing to cycle — press F to list Fight targets first.";
                return;
            }
            highlightIndex = (highlightIndex + 1) % candidates.Count;
            rejectionLine = string.Empty;
        }

        /// Enter. The ONLY mutating input: submits a Fight against the
        /// highlighted candidate and nothing else. With no open selection it
        /// just shows a hint.
        public bool ConfirmHighlighted()
        {
            if (!DemoReady) return false;
            if (!TryGetHighlightedTarget(out var target))
            {
                rejectionLine = "No target selected — press F to list Fight targets, "
                                + "Tab to choose, then Enter.";
                outcomeLine = string.Empty;
                return false;
            }

            var state = controller.State;

            // Snapshot everything the outcome line needs: a destroyed card is
            // gone from the state by the time we describe it.
            if (!state.TryGetCardState(attackerId, out var attackerBefore))
            {
                rejectionLine = $"{DisplayNameOf(attackerId)} was destroyed — it can't Fight. Press 0 for a fresh board.";
                outcomeLine = string.Empty;
                return false;
            }
            var beforeOrientation = attackerBefore.Orientation;
            string attackerName = DisplayNameOf(attackerId);
            var occupantId = candidates[highlightIndex].BestOccupant;
            string targetName = DisplayNameOf(occupantId);
            long targetLight = state.TryGetCardState(occupantId, out var occupantBefore)
                ? occupantBefore.Light : 0;

            bool accepted = controller.TryFight(attackerId, target);

            if (!accepted)
            {
                rejectionLine =
                    $"Fight REFUSED against {targetName} at {Describe(target)}.\n"
                    + "  Nothing changed: no Down paid, no counter added.\n"
                    + "  " + RefusalHint(state);
                outcomeLine = string.Empty;
                // Re-read so the list reflects whatever the engine still
                // allows, WITHOUT discarding the refusal we just wrote.
                RefreshCandidates();
                return false;
            }

            rejectionLine = string.Empty;
            outcomeLine = BuildOutcome(
                attackerName, beforeOrientation, targetName, occupantId, target, targetLight);

            // Confirming closes the decision and re-opens a fresh, honest list:
            // after a hit the attacker is one rung lower and the board changed.
            RefreshCandidates();
            return true;
        }

        /// A plain-words guess at WHY the engine said no, built only from
        /// state the demo can see without re-implementing a rule: the
        /// attacker's own Down eligibility, and the turn/step/active player.
        /// Phrased as a likely cause, never as the engine's verdict.
        private string RefusalHint(LedgeGameState state)
        {
            if (!state.TryGetCardState(attackerId, out var cs))
                return $"{DisplayNameOf(attackerId)} is no longer on the board.";
            if (!cs.Orientation.CanDown())
                return $"{DisplayNameOf(attackerId)} is Unconscious and cannot pay the "
                       + "Down cost, so no Fight can be submitted. Press F to re-read the board.";

            bool myTurn = state.ActivePlayerIndex == cs.OwnerIndex;
            if (state.TurnStep != LedgeTurnStep.Execution || !myTurn)
                return $"The match is on turn {state.TurnNumber}, step {state.TurnStep}, "
                       + $"active {state.Players[state.ActivePlayerIndex].DisplayName} — "
                       + "a Fight is only legal in the attacker's own Execution step.";

            return "The engine rejected this Fight. Press F to re-read the board.";
        }

        private string BuildOutcome(
            string attackerName, LedgeOrientation beforeOrientation,
            string targetName, LedgeCardId occupantId, LedgePosition target, long targetLight)
        {
            var state = controller.State;
            var line = new StringBuilder();
            line.Append(attackerName).Append(" fought ").Append(targetName)
                .Append(" at ").Append(Describe(target)).Append('.').Append('\n');
            if (state.TryGetCardState(attackerId, out var attackerAfter))
                line.Append("  Cost: ").Append(attackerName).Append(" paid Down: ")
                    .Append(Word(beforeOrientation)).Append(" -> ")
                    .Append(Word(attackerAfter.Orientation)).Append('\n');
            // v10: the exchange exactly as the engine executed it — the same
            // LedgeFightOutcome the target list predicted.
            if (state.LastFight != null)
                line.Append("  ").Append(LedgeTargetReasons.DescribeExecutedFight(state, state.LastFight, DisplayNameOf));
            return line.ToString();
        }

        // ---- HUD composition ----

        private void RefreshHud()
        {
            if (hud == null) return;
            hud.Text = BuildHudText();
        }

        /// The exact string shown in the Game view. Public so a PlayMode test
        /// can assert on the readout itself rather than only on game state.
        ///
        /// COLLAPSED BY DEFAULT (v4). v3 appended everything unconditionally —
        /// the full per-candidate target table, the disabled-keys trivia, and
        /// multi-line outcome/refusal blocks — and the panel grew worst
        /// exactly in the post-action and menu-armed states Lake needs to read
        /// the board in. Now:
        ///
        ///   always      title, control hint, help-toggle cue, turn line,
        ///               attacker line, a ONE-LINE target summary, and the
        ///               outcome / refusal / unavailable text
        ///   H expanded  the per-candidate target table and the disabled-keys
        ///               hint
        ///
        /// outcomeLine, rejectionLine and unavailableReason are NEVER
        /// collapsed: they are the only feedback that a Fight was refused and
        /// that nothing was spent, so hiding them would make a refusal
        /// indistinguishable from a dead keypress.
        public string BuildHudText()
        {
            sb.Clear();
            sb.Append("LEDGE — FIGHT DEMO v11").Append('\n');
            sb.Append(ControlHint).Append('\n');
            sb.Append(LayoutHint).Append('\n');
            sb.Append(HelpToggleHint).Append('\n');
            sb.Append("Layout: ").Append(LayoutWords(Layout)).Append('\n');
            if (ShowHelp) sb.Append(DisabledKeysHint).Append('\n');

            if (!DemoReady)
            {
                sb.Append('\n').Append(string.IsNullOrEmpty(unavailableReason)
                    ? "Fight demo unavailable."
                    : unavailableReason);
                return sb.ToString();
            }

            var state = controller.State;
            sb.Append('\n');
            sb.Append("Turn ").Append(state.TurnNumber)
              .Append("   step ").Append(state.TurnStep)
              .Append("   active ").Append(state.Players[state.ActivePlayerIndex].DisplayName)
              .Append('\n');
            if (ShowHelp)
                sb.Append("  encounter scale ").Append(state.EncounterScale)
                  .Append(" (1 counter = ")
                  .Append(LedgeEncounterScale.CounterValue(state.EncounterScale)).Append(')')
                  .Append('\n');

            AppendAttackerLine(state);

            if (!selectionOpen)
            {
                sb.Append('\n').Append("Targets: hidden — press F to list them.").Append('\n');
            }
            else if (candidates.Count == 0)
            {
                sb.Append('\n').Append("Targets: no legal Fight targets.").Append('\n');
            }
            else if (ShowHelp)
            {
                AppendTargetList(state);
            }
            else
            {
                AppendTargetSummary(state);
            }

            if (!string.IsNullOrEmpty(outcomeLine))
                sb.Append('\n').Append("Result:").Append('\n').Append(outcomeLine).Append('\n');
            if (!string.IsNullOrEmpty(rejectionLine))
                sb.Append('\n').Append(rejectionLine).Append('\n');

            return sb.ToString();
        }

        /// The collapsed target readout: how many targets, which one is
        /// highlighted, and the unpayable-cost warning. One or two lines
        /// instead of the full table, because the on-board markers already
        /// show WHERE every target is — the HUD only has to say which is
        /// currently armed.
        private void AppendTargetSummary(LedgeGameState state)
        {
            bool canPay = state.TryGetCardState(attackerId, out var attackerNow)
                          && attackerNow.Orientation.CanDown();
            sb.Append('\n').Append("Fight targets: ").Append(candidates.Count);
            if (TryGetHighlightedTarget(out var highlighted))
            {
                var occupant = candidates[highlightIndex].BestOccupant;
                sb.Append("   armed: ").Append(DisplayNameOf(occupant))
                  .Append(" (").Append(Describe(highlighted)).Append(')');
            }
            sb.Append('\n');
            if (!canPay)
                sb.Append("  (NONE submittable now — the attacker cannot pay the Down ")
                  .Append("cost. Enter will be refused.)").Append('\n');
            sb.Append("  Press H for the full target list.").Append('\n');
        }

        private void AppendAttackerLine(LedgeGameState state)
        {
            // v10: Fights are two-way, so the attacker can be destroyed.
            if (!state.TryGetCardState(attackerId, out var cs))
            {
                sb.Append('\n').Append("Attacker: ").Append(DisplayNameOf(attackerId))
                  .Append(" — DESTROYED, no longer on the board. Press 0 for a fresh board.").Append('\n');
                return;
            }
            sb.Append('\n');
            sb.Append("Attacker: ").Append(DisplayNameOf(attackerId))
              .Append("  at ").Append(Describe(cs.Position))
              .Append("  Light ").Append(cs.Light)
              .Append('\n');
            // THE MINIMAL CUE (v6). One word, on a line that already exists:
            // who controls the card you are acting with. v5 showed no owner
            // anywhere, which is why a mis-seated card could read as the
            // other player's without anything on screen contradicting it.
            sb.Append("  Controlled by: ").Append(state.Players[cs.OwnerIndex].DisplayName)
              .Append(" (you)").Append('\n');
            sb.Append("  Orientation: ").Append(Word(cs.Orientation))
              .Append(cs.Orientation.CanDown()
                  ? "  — can still pay the Down cost"
                  : "  — CANNOT pay the Down cost (unconscious)")
              .Append('\n');
        }

        private void AppendTargetList(LedgeGameState state)
        {
            bool haveSuggestion = TryGetSuggestedTarget(out var suggested);
            bool canPay = state.TryGetCardState(attackerId, out var attackerNow)
                          && attackerNow.Orientation.CanDown();

            sb.Append('\n').Append("Fight targets (").Append(candidates.Count).Append("):").Append('\n');

            // Presentation only — the list below is NOT filtered. The matcher
            // still decides what is a legal target; this note just stops the
            // highlighted "(suggested)" row being read as actionable when the
            // attacker itself can no longer pay the Down cost. Filtering the
            // candidates here would be new legality logic living in the demo.
            if (!canPay)
                sb.Append("  (NONE of these can be submitted right now — the attacker ")
                  .Append("cannot pay the Down cost. Enter will be refused.)").Append('\n');

            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                sb.Append(i == highlightIndex ? "> " : "  ");
                sb.Append(i + 1).Append(". ").Append(DisplayNameOf(c.BestOccupant));
                sb.Append("  ").Append(Describe(c.Position));

                long light = state.TryGetCardState(c.BestOccupant, out var occ) ? occ.Light : 0;
                // v10: counters live on the card itself.
                int darkCount = occ != null ? occ.Energy.DarkCount : 0;
                long darkMagnitude = LedgeEncounterScale.Magnitude(darkCount, state.EncounterScale);

                // v6: whose card it is, from the engine's own OwnerIndex.
                // Part of the same minimal cue as the attacker line — the
                // thing v5 never said out loud.
                if (state.TryGetCardState(c.BestOccupant, out var ownerState))
                    sb.Append("  [").Append(state.Players[ownerState.OwnerIndex].DisplayName)
                      .Append(']');

                sb.Append("  Light ").Append(light)
                  .Append("  dark ").Append(darkMagnitude)
                  .Append(" (").Append(darkCount)
                  .Append(darkCount == 1 ? " counter)" : " counters)");

                // v9: a TIE is reported as a tie. The suggestion among tied
                // targets is only the first in board order (LedgeFightMatcher
                // .IsTie) — saying "suggested" alone would read as "better".
                if (c.Outcome != null)
                    sb.Append("  -> ").Append(LedgeFightMatcher.DescribeOutcome(c.Outcome));
                int place = LedgeFightMatcher.PreferencePlaceOf(candidates, i, out int sharedBy);
                if (sharedBy > 1) sb.Append("  (tied ").Append(place == 1 ? "1st" : $"#{place}").Append(')');
                if (haveSuggestion && c.Position == suggested)
                    sb.Append(canPay
                        ? (sharedBy > 1 ? "  (suggested: first of the tie in board order)" : "  (suggested)")
                        : "  (would be suggested)");
                sb.Append('\n');
            }
        }

        private void OnDestroy()
        {
            foreach (var so in runtimeCards)
                if (so != null) Destroy(so);
            runtimeCards.Clear();
            if (runtimeScenario != null) Destroy(runtimeScenario);
            runtimeScenario = null;
        }

        // ---- Plain-words helpers ----

        /// Lake's Down-ladder vocabulary (CP003 decision #2).
        public static string Word(LedgeOrientation o)
        {
            if (o.IsUnconscious()) return "Unconscious";
            if (o.IsConfused()) return "Confused";
            if (o.IsKneeling()) return "Kneeling";
            return "Standing";
        }

        private static string Describe(LedgePosition pos) =>
            $"zone {pos.ZoneId} space {pos.SpaceId}";

        /// Resolves a runtime id back to its authored name through the
        /// controller's catalog; falls back to the id so an unregistered
        /// ad-hoc card still renders something truthful.
        public string DisplayNameOf(LedgeCardId id)
        {
            if (controller != null
                && controller.TryGetCardData(id, out var data)
                && data != null
                && !string.IsNullOrEmpty(data.displayName))
                return data.displayName;
            return $"Card#{id.Value}";
        }
    }
}
