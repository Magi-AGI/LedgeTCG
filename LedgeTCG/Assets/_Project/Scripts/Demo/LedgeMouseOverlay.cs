using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeTCG.Demo
{
    /// What the player is being told about one space.
    ///
    /// Every kind is distinguished by SHAPE and TEXT as well as colour:
    /// colour alone is unusable for a colour-blind player and invisible in a
    /// greyscale screenshot, and this demo's whole point is "which spaces can
    /// I act on". See LedgeMouseOverlay for the glyph each one draws.
    public enum LedgeMarkerKind
    {
        /// The picked card's own space, with no movement left.
        Source = 0,
        /// The picked card's own space, with a posture change on offer (the
        /// orientation ladder — standing up or kneeling IN PLACE).
        SourceWithMove = 1,
        /// A legal Fight target holding an enemy.
        Attack = 2,
        /// A legal Fight target holding only neutral cards.
        AttackNeutral = 3,
        /// A legal Fight target that is the attacker's OWN ally, reachable
        /// only because the attacker is confused. Legal, and flagged.
        AttackConfusedAlly = 4,
        /// An occupied touching hex that yields no legal action.
        NoAction = 5,
        /// v9: an EMPTY touching hex on the card's own board that its free
        /// move can step into (LedgeMovement). A destination, not a target.
        Move = 6,
    }

    /// One space's advice, as a plain value so a PlayMode test can assert the
    /// highlight set without touching a single UI type.
    public readonly struct LedgeBoardMarker
    {
        public readonly LedgePosition Position;
        public readonly LedgeMarkerKind Kind;
        /// The on-board glyph text, e.g. "<< ATTACK >>".
        public readonly string Label;
        /// How many legal actions a right-click here would find.
        public readonly int OptionCount;

        /// v9, attack kinds only: this target's place among the legal Fight
        /// targets (1 = suggested first), with TIED targets sharing a place —
        /// LedgeFightMatcher.PreferencePlaceOf. 0 for the other kinds.
        public readonly int PreferencePlace;

        /// v9, attack kinds only: how many legal targets share that place
        /// (1 = not tied). 0 for the other kinds.
        public readonly int SharedBy;

        /// v9, Move only: where the stepping card stands now, so the overlay
        /// can point the move arrow from there into this hex.
        public readonly LedgePosition? From;

        public LedgeBoardMarker(
            LedgePosition position, LedgeMarkerKind kind, string label, int optionCount)
            : this(position, kind, label, optionCount, 0, 0, null)
        {
        }

        public LedgeBoardMarker(
            LedgePosition position, LedgeMarkerKind kind, string label, int optionCount,
            int preferencePlace, int sharedBy, LedgePosition? from)
        {
            Position = position;
            Kind = kind;
            Label = label ?? string.Empty;
            OptionCount = optionCount;
            PreferencePlace = preferencePlace;
            SharedBy = sharedBy;
            From = from;
        }

        public bool IsAttack =>
            Kind == LedgeMarkerKind.Attack || Kind == LedgeMarkerKind.AttackNeutral
            || Kind == LedgeMarkerKind.AttackConfusedAlly;

        /// True when this attack target is tied with at least one other.
        public bool IsTied => IsAttack && SharedBy > 1;

        public override string ToString() =>
            $"zone{Position.ZoneId}/space{Position.SpaceId}={Kind}({OptionCount})";
    }

    /// Draws the marker set on the board (v9 reticules).
    ///
    /// Owns no game knowledge: LedgeMouseDemo computes the markers from the
    /// rules and hands them over, exactly as LedgeFightDemo hands a finished
    /// string to LedgeFightDemoHud. That keeps every legality question on the
    /// engine side of the boundary.
    ///
    /// TWO RETICULE FAMILIES, NEVER CONFUSABLE (v9, CP024). When a card is
    /// selected both are drawn at once:
    ///
    ///   TARGET (Fight)   four corner BRACKETS locked around the target card
    ///                    plus a medium hex ring; label "<< ATTACK ... >>"
    ///                    (tied targets say "tied").
    ///   MOVE (step)      an ARROW from the selected card into the empty hex
    ///                    plus a thin hex ring; label "MOVE HERE".
    ///
    /// and the others keep their v8 meaning:
    ///
    ///   Source           thin single ring          "[[ SOURCE ]]"
    ///   SourceWithMove   THICK double ring         "[[ SOURCE ]] [ KNEEL ]"
    ///                                              (posture in place — a
    ///                                              card's own hex is never a
    ///                                              MOVE destination)
    ///   AttackNeutral    brackets + a short dash   "<< ATTACK (neutral) ... >>"
    ///   AttackConfusedAlly brackets + a long bar   "<< ATTACK YOUR OWN (confused) >>"
    ///   NoAction         hairline ring             "- no action -"
    ///
    /// REDUNDANT ENCODING, deliberately: shape, label text AND colour (v9
    /// tints through the material, which URP Unlit honours — v8's vertex
    /// colours were ignored, so every ring drew white). None of it depends on
    /// telling two tints apart.
    ///
    /// NON-OCCLUDING BY CONSTRUCTION (v9). Nothing is drawn over a card face:
    ///   * every line that frames a CARD (rings, brackets, the neutral dash and
    ///     the confused bar) is drawn just BELOW the table plane, so any part
    ///     that strays under a card is hidden by the card itself — and the
    ///     brackets sit outside the card's footprint anyway;
    ///   * the only lines drawn above the table are a MOVE marker's, which
    ///     live in an EMPTY hex;
    ///   * every label sits on a small dark PLATE (so a ring line passing
    ///     near it can never make it unreadable) and is placed where it
    ///     overlaps no card's footprint and no other label — preferring spots
    ///     clear of every other reticule too — checked against the live board.
    ///     A label with no card-free spot is hidden rather than drawn over a
    ///     card.
    /// TryFindOcclusion re-checks all of that against what is actually drawn,
    /// so a test or the smoke run can prove it instead of assuming it.
    public sealed class LedgeMouseOverlay : MonoBehaviour
    {
        public const string RootName = "LedgeMouseOverlayRoot";

        /// Lifted off the board so an above-table glyph does not z-fight the
        /// hex outline. Only labels and MOVE markers (empty hexes) use it.
        public const float Lift = 0.03f;

        /// v8: height of the RINGS relative to the board plane — just BELOW
        /// it. The rings are camera-facing ribbons (LineAlignment.View), so
        /// the thickest one rises ~0.01 toward the camera from its centre
        /// line; centred below the table, its top edge stays under every
        /// card's base quad (0.001) and printed face (0.003). The rings
        /// therefore FRAME a card instead of striking through it.
        public const float RingHeight = -0.01f;

        /// v9: the bracket/flag lines are a little thicker than the rings, so
        /// they sit a little deeper below the table for the same guarantee.
        public const float BracketHeight = -0.02f;

        /// v9: half the side of the square every card is treated as covering
        /// on the table — the larger card side (0.80) halved, plus a margin,
        /// so a KNEELING (turned) card is covered too.
        public const float CardFootprintHalf = 0.41f;

        /// Corner brackets: where their corner sits (outside the footprint)
        /// and how long each arm is.
        private const float BracketCorner = 0.455f;
        private const float BracketArm = 0.17f;

        /// v9: half the side of the square a marker's reticule (ring, brackets,
        /// arrow) is treated as occupying, for keeping OTHER labels off it.
        public const float ReticuleFootprintHalf = 0.5f;

        /// v9: label plates sit between the reticule lines (at or below the
        /// table) and the label text.
        private const float PlateHeight = 0.006f;
        private const float TextHeight = 0.012f;
        private static readonly Color PlateColor = new(0.07f, 0.07f, 0.09f, 1f);
        private static Mesh plateMesh;

        private Transform root;
        private readonly List<MarkerVisual> pool = new();
        private readonly List<Material> ownedMaterials = new();
        private readonly List<Rect> cardRects = new();
        private readonly List<Rect> labelRects = new();
        private readonly List<Rect> reticuleRects = new();
        private readonly List<bool> labelShown = new();
        private int visibleCount;

        /// How many marker visuals are currently switched on. The overlay's
        /// own testable claim: the board shows exactly this many cues.
        public int VisibleMarkerCount => visibleCount;

        /// Everything currently drawn, in draw order, as "pos=Kind" strings.
        /// Lets a test prove the OVERLAY agrees with the model instead of
        /// assuming the handoff worked.
        public IReadOnlyList<string> VisibleSummaries
        {
            get
            {
                var list = new List<string>(visibleCount);
                for (int i = 0; i < visibleCount && i < pool.Count; i++)
                    list.Add(pool[i].Summary);
                return list;
            }
        }

        /// v9: the label text each visible marker is showing, in draw order.
        public IReadOnlyList<string> VisibleLabels
        {
            get
            {
                var list = new List<string>(visibleCount);
                for (int i = 0; i < visibleCount && i < pool.Count; i++)
                    list.Add(pool[i].LabelText);
                return list;
            }
        }

        /// v9: the table-plane (world X, world Z) rectangle each visible
        /// label (with its plate) occupies, in draw order — Rect.zero for a
        /// label that found no card-free spot and was hidden.
        public IReadOnlyList<Rect> VisibleLabelRects => labelRects;

        /// v9: how many labels had to be hidden because every candidate spot
        /// overlapped a card. Expected to be 0 on the demo board.
        public int HiddenLabelCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < labelShown.Count; i++) if (!labelShown[i]) n++;
                return n;
            }
        }

        /// v9: how many visible markers draw the TARGET brackets, and how many
        /// draw the MOVE arrow — what is on screen, not what was asked for.
        public int VisibleBracketMarkers
        {
            get
            {
                int n = 0;
                for (int i = 0; i < visibleCount && i < pool.Count; i++)
                    if (pool[i].DrawsBrackets) n++;
                return n;
            }
        }

        public int VisibleArrowMarkers
        {
            get
            {
                int n = 0;
                for (int i = 0; i < visibleCount && i < pool.Count; i++)
                    if (pool[i].DrawsArrow) n++;
                return n;
            }
        }

        // ---------------- v10: the THREAT BAND ----------------

        /// The band's tint: a faint amber, deliberately far from the attack
        /// red and the move cyan, and low enough in alpha to read as "range",
        /// not as a target.
        public static readonly Color BandColor = new(1f, 0.62f, 0.22f, 0.18f);

        /// Just above the table and BELOW every card face (a card's face quad
        /// sits at +0.001), so the band tints the bare hexes and only the rim
        /// of an occupied one — it can never cover a card.
        public const float BandHeight = 0.0005f;

        private const float BandCanvasUnit = 0.001f;
        private Canvas bandCanvas;
        private readonly List<Image> bandImages = new();
        private readonly List<LedgePosition> bandPositions = new();
        private static Sprite hexSprite;

        /// How many band hexes are drawn right now.
        public int VisibleBandCount => bandPositions.Count;

        /// The spaces the band currently covers, in the order given.
        public IReadOnlyList<LedgePosition> BandPositions => bandPositions;

        /// v10 (CP025): a very faint highlight over EVERY space the selected
        /// card can reach across the seam — empty ones included — so the
        /// row-based range itself is visible (Lake: "a general zone that shows
        /// the threat"). Separate from the target brackets (actual legal
        /// targets) and from the outcome cue on their labels.
        public void ShowBand(LedgeMatchController controller, IReadOnlyList<LedgePosition> spaces)
        {
            EnsureRoot();
            bandPositions.Clear();
            if (controller == null || spaces == null || spaces.Count == 0)
            {
                HideBandImages(0);
                return;
            }
            if (bandCanvas == null) BuildBandCanvas();
            float tableY = controller.transform.position.y;
            bandCanvas.transform.position = new Vector3(0f, tableY + BandHeight, 0f);
            bandCanvas.transform.rotation = LedgeWorldTextOrientation.Flat;
            bandCanvas.transform.localScale = new Vector3(BandCanvasUnit, BandCanvasUnit, 1f);
            var canvasRect = (RectTransform)bandCanvas.transform;

            int used = 0;
            for (int i = 0; i < spaces.Count; i++)
            {
                var pos = spaces[i];
                if (!controller.TryGetZoneView(pos.ZoneId, out var view) || view == null) continue;
                Vector3 world;
                try
                {
                    world = view.transform.TransformPoint(view.LocalPositionFor(pos, 0, controller.CardThickness));
                }
                catch (System.Exception)
                {
                    continue;
                }
                while (bandImages.Count <= used) bandImages.Add(NewBandImage(bandImages.Count));
                var img = bandImages[used];
                img.gameObject.SetActive(true);
                var local = canvasRect.InverseTransformPoint(world);
                var rt = img.rectTransform;
                float size = view.HexSize * 2f * 0.97f / BandCanvasUnit;
                rt.sizeDelta = new Vector2(size, size);
                rt.anchoredPosition = new Vector2(local.x, local.y);
                img.color = BandColor;
                bandPositions.Add(pos);
                used++;
            }
            HideBandImages(used);
        }

        public void HideBand()
        {
            bandPositions.Clear();
            HideBandImages(0);
        }

        private void HideBandImages(int from)
        {
            for (int i = from; i < bandImages.Count; i++)
                if (bandImages[i] != null) bandImages[i].gameObject.SetActive(false);
        }

        private void BuildBandCanvas()
        {
            var go = new GameObject("ThreatBand");
            go.transform.SetParent(root, false);
            bandCanvas = go.AddComponent<Canvas>();
            bandCanvas.renderMode = RenderMode.WorldSpace;
            var rt = (RectTransform)bandCanvas.transform;
            rt.sizeDelta = new Vector2(100f, 100f);
            rt.pivot = new Vector2(0.5f, 0.5f);
        }

        private Image NewBandImage(int index)
        {
            var go = new GameObject($"BandHex_{index}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(bandCanvas.transform, false);
            var img = go.GetComponent<Image>();
            img.sprite = HexSprite();
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            return img;
        }

        /// A POINTY-TOP hexagon (vertex toward +Z on the table), the same
        /// orientation as the board's own hex outlines (LedgeZoneView), as a
        /// white-on-transparent sprite so the Image tint sets its colour.
        private static Sprite HexSprite()
        {
            if (hexSprite != null) return hexSprite;
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                name = "LedgeBandHex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var px = new Color32[n * n];
            float r = n * 0.5f - 1f;
            float sqrt3 = Mathf.Sqrt(3f);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float fx = Mathf.Abs(x + 0.5f - n * 0.5f);
                float fy = Mathf.Abs(y + 0.5f - n * 0.5f);
                // Signed distance (in pixels) inside the pointy-top hexagon.
                float d = Mathf.Min(sqrt3 * 0.5f * r - fx, (r - fy - fx / sqrt3) * (sqrt3 * 0.5f));
                byte a = (byte)(Mathf.Clamp01(d + 0.5f) * 255f);
                px[y * n + x] = new Color32(255, 255, 255, a);
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            hexSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
            hexSprite.name = "LedgeBandHex";
            return hexSprite;
        }

        public void Show(LedgeMatchController controller, IReadOnlyList<LedgeBoardMarker> markers)
        {
            EnsureRoot();
            visibleCount = 0;
            labelRects.Clear();
            labelShown.Clear();
            if (controller == null || markers == null)
            {
                HideFrom(0);
                return;
            }

            CollectCardRects(controller, cardRects);
            float tableY = controller.transform.position.y;

            // Every marker's reticule footprint, so a label prefers a spot
            // that crosses no OTHER reticule (its own is handled by placement).
            reticuleRects.Clear();
            var reticuleOwner = new List<int>(markers.Count);
            for (int i = 0; i < markers.Count; i++)
            {
                if (!controller.TryGetSpaceWorldPosition(markers[i].Position, out var w)) continue;
                reticuleRects.Add(new Rect(w.x - ReticuleFootprintHalf, w.z - ReticuleFootprintHalf,
                    ReticuleFootprintHalf * 2f, ReticuleFootprintHalf * 2f));
                reticuleOwner.Add(i);
            }

            // MOVE markers first: their labels are pinned inside their own
            // empty hex, so the labels that sit beside cards are placed
            // around them rather than the other way round.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < markers.Count; i++)
                {
                    var marker = markers[i];
                    bool isMove = marker.Kind == LedgeMarkerKind.Move;
                    if ((pass == 0) != isMove) continue;
                    if (!controller.TryGetSpaceWorldPosition(marker.Position, out var world)) continue;

                    Vector3? from = null;
                    if (marker.From.HasValue
                        && controller.TryGetSpaceWorldPosition(marker.From.Value, out var fromWorld))
                        from = fromWorld;

                    var others = new List<Rect>(reticuleRects.Count);
                    for (int r = 0; r < reticuleRects.Count; r++)
                        if (reticuleOwner[r] != i) others.Add(reticuleRects[r]);

                    var visual = Rent(visibleCount);
                    var labelRect = visual.Apply(
                        marker, world, from, HexSizeFor(controller, marker), tableY,
                        cardRects, labelRects, others, out bool shown);
                    labelRects.Add(shown ? labelRect : Rect.zero);
                    labelShown.Add(shown);
                    visibleCount++;
                }
            }

            HideFrom(visibleCount);
        }

        public void Hide()
        {
            visibleCount = 0;
            labelRects.Clear();
            labelShown.Clear();
            HideFrom(0);
            HideBand();
        }

        /// v9: proves the reticules hide no card art, name or stats.
        ///
        /// Checks what is ACTUALLY drawn right now: every active line point
        /// above the table plane must lie outside every card's footprint, and
        /// every visible label rectangle must overlap no card footprint and no
        /// other label. Returns false when all is clear; otherwise true with a
        /// description of the first offender.
        public bool TryFindOcclusion(LedgeMatchController controller, out string detail)
        {
            detail = string.Empty;
            if (controller == null) return false;
            var cards = new List<Rect>();
            CollectCardRects(controller, cards);
            float tableY = controller.transform.position.y;

            for (int v = 0; v < visibleCount && v < pool.Count; v++)
            {
                foreach (var lr in pool[v].ActiveLines())
                {
                    float halfWidth = Mathf.Max(lr.startWidth, lr.endWidth) * 0.5f;
                    for (int i = 0; i < lr.positionCount; i++)
                    {
                        var w = lr.transform.TransformPoint(lr.GetPosition(i));
                        if (w.y < tableY) continue; // below the table: a card above hides it
                        var dot = new Rect(w.x - halfWidth, w.z - halfWidth, halfWidth * 2f, halfWidth * 2f);
                        for (int c = 0; c < cards.Count; c++)
                        {
                            if (!cards[c].Overlaps(dot)) continue;
                            detail = $"{pool[v].Summary}: line '{lr.name}' point {i} at "
                                     + $"({w.x:F3},{w.y:F3},{w.z:F3}) is above the table over a card";
                            return true;
                        }
                    }
                }
            }

            for (int i = 0; i < labelRects.Count; i++)
            {
                if (i < labelShown.Count && !labelShown[i]) continue;
                for (int c = 0; c < cards.Count; c++)
                {
                    if (!labelRects[i].Overlaps(cards[c])) continue;
                    detail = $"label {i} '{(i < pool.Count ? pool[i].LabelText : "?")}' {labelRects[i]} "
                             + $"overlaps card footprint {cards[c]}";
                    return true;
                }
                for (int j = i + 1; j < labelRects.Count; j++)
                {
                    if (j < labelShown.Count && !labelShown[j]) continue;
                    if (!labelRects[i].Overlaps(labelRects[j])) continue;
                    detail = $"labels {i} and {j} overlap";
                    return true;
                }
            }
            return false;
        }

        /// The table-plane footprint of every card on the board, as squares
        /// of CardFootprintHalf around each occupied space's centre.
        private static void CollectCardRects(LedgeMatchController controller, List<Rect> into)
        {
            into.Clear();
            var state = controller.State;
            if (state == null) return;
            foreach (var kv in state.CardStates)
            {
                if (!controller.TryGetZoneView(kv.Value.Position.ZoneId, out var view) || view == null) continue;
                var local = view.LocalPositionFor(kv.Value.Position, 0, controller.CardThickness);
                var w = view.transform.TransformPoint(local);
                into.Add(new Rect(w.x - CardFootprintHalf, w.z - CardFootprintHalf,
                    CardFootprintHalf * 2f, CardFootprintHalf * 2f));
            }
        }

        private static float HexSizeFor(LedgeMatchController controller, LedgeBoardMarker marker) =>
            controller.TryGetZoneView(marker.Position.ZoneId, out var view) && view != null
                ? view.HexSize
                : 0.6f;

        private void EnsureRoot()
        {
            if (root != null) return;
            var go = new GameObject(RootName);
            go.transform.SetParent(transform, false);
            root = go.transform;
        }

        private MarkerVisual Rent(int index)
        {
            while (pool.Count <= index)
                pool.Add(MarkerVisual.Create(root, pool.Count, ownedMaterials));
            var visual = pool[index];
            visual.SetActive(true);
            return visual;
        }

        private void HideFrom(int index)
        {
            for (int i = index; i < pool.Count; i++) pool[i].SetActive(false);
        }

        private void OnDestroy()
        {
            foreach (var mat in ownedMaterials)
                if (mat != null) Destroy(mat);
            ownedMaterials.Clear();
            pool.Clear();
            if (root != null) Destroy(root.gameObject);
            root = null;
        }

        /// One reusable marker: a hex ring, an optional inner ring, four
        /// optional corner brackets (TARGET), an optional flag line, an
        /// optional arrow (MOVE), and a label.
        private sealed class MarkerVisual
        {
            private GameObject go;
            private LineRenderer ring;
            private LineRenderer innerRing;
            private readonly LineRenderer[] brackets = new LineRenderer[4];
            private LineRenderer flag;
            private LineRenderer arrowShaft;
            private LineRenderer arrowHead;
            private TextMeshPro label;
            private GameObject plate;

            public string Summary { get; private set; } = string.Empty;
            public string LabelText => label != null ? label.text : string.Empty;
            public bool DrawsBrackets => brackets[0] != null && brackets[0].gameObject.activeSelf;
            public bool DrawsArrow => arrowShaft != null && arrowShaft.gameObject.activeSelf;

            public static MarkerVisual Create(
                Transform parent, int index, List<Material> ownedMaterials)
            {
                var visual = new MarkerVisual();
                visual.go = new GameObject($"Marker_{index}");
                visual.go.transform.SetParent(parent, false);

                visual.ring = MakeLine(visual.go.transform, "Ring", 6, true, ownedMaterials);
                visual.innerRing = MakeLine(visual.go.transform, "InnerRing", 6, true, ownedMaterials);
                for (int b = 0; b < 4; b++)
                    visual.brackets[b] = MakeLine(visual.go.transform, $"Bracket{b}", 3, false, ownedMaterials);
                visual.flag = MakeLine(visual.go.transform, "Flag", 2, false, ownedMaterials);
                visual.arrowShaft = MakeLine(visual.go.transform, "ArrowShaft", 2, false, ownedMaterials);
                visual.arrowHead = MakeLine(visual.go.transform, "ArrowHead", 3, false, ownedMaterials);

                var labelGo = new GameObject("Label");
                labelGo.transform.SetParent(visual.go.transform, false);
                // Lay the text flat on the tabletop, READABLE from above —
                // same shared helper LedgeCardView uses for its name label.
                labelGo.transform.localRotation = LedgeWorldTextOrientation.Flat;
                visual.label = labelGo.AddComponent<TextMeshPro>();
                visual.label.alignment = TextAlignmentOptions.Center;
                visual.label.enableAutoSizing = false;
                visual.label.fontSize = 1.0f;
                visual.label.fontStyle = FontStyles.Bold;
                visual.label.richText = false;
                visual.label.textWrappingMode = TextWrappingModes.NoWrap;
                visual.label.rectTransform.sizeDelta = new Vector2(4f, 0.6f);

                // The label's dark plate: a flat quad facing up, built here so
                // it carries no collider and needs no primitive asset.
                visual.plate = new GameObject("LabelPlate");
                visual.plate.transform.SetParent(visual.go.transform, false);
                visual.plate.AddComponent<MeshFilter>().sharedMesh = PlateMesh();
                var plateRenderer = visual.plate.AddComponent<MeshRenderer>();
                plateRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                plateRenderer.receiveShadows = false;
                var shader = LedgeShaderFallback.ResolveUnlit();
                if (shader != null)
                {
                    var mat = new Material(shader) { color = PlateColor };
                    ownedMaterials.Add(mat);
                    plateRenderer.sharedMaterial = mat;
                }

                visual.SetActive(false);
                return visual;
            }

            /// A unit quad in the XZ plane, wound to face +Y (up, toward the camera).
            private static Mesh PlateMesh()
            {
                if (plateMesh != null) return plateMesh;
                plateMesh = new Mesh { name = "LedgeLabelPlate" };
                plateMesh.vertices = new[]
                {
                    new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f),
                    new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f),
                };
                plateMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                plateMesh.RecalculateNormals();
                plateMesh.RecalculateBounds();
                return plateMesh;
            }

            private static LineRenderer MakeLine(
                Transform parent, string name, int points, bool loop,
                List<Material> ownedMaterials)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.loop = loop;
                lr.positionCount = points;
                lr.numCapVertices = 0;
                lr.numCornerVertices = 0;
                lr.alignment = LineAlignment.View;

                var shader = LedgeShaderFallback.ResolveUnlit();
                if (shader != null)
                {
                    var mat = new Material(shader);
                    ownedMaterials.Add(mat);
                    lr.sharedMaterial = mat;
                }
                return lr;
            }

            public void SetActive(bool active)
            {
                if (go != null) go.SetActive(active);
            }

            public IEnumerable<LineRenderer> ActiveLines()
            {
                if (ring.gameObject.activeSelf) yield return ring;
                if (innerRing.gameObject.activeSelf) yield return innerRing;
                for (int b = 0; b < 4; b++)
                    if (brackets[b].gameObject.activeSelf) yield return brackets[b];
                if (flag.gameObject.activeSelf) yield return flag;
                if (arrowShaft.gameObject.activeSelf) yield return arrowShaft;
                if (arrowHead.gameObject.activeSelf) yield return arrowHead;
            }

            /// Draws `marker` and returns the label's table-plane rectangle
            /// (with `shown` false when the label had to be hidden).
            public Rect Apply(
                LedgeBoardMarker marker, Vector3 world, Vector3? from, float hexSize, float tableY,
                List<Rect> cardRects, List<Rect> placedLabels, List<Rect> otherReticules, out bool shown)
            {
                Summary = marker.ToString();
                go.transform.position = new Vector3(world.x, tableY, world.z);
                go.transform.rotation = Quaternion.identity;

                var style = StyleFor(marker.Kind);
                bool isMove = marker.Kind == LedgeMarkerKind.Move;

                // Rings frame a card from below the table; a MOVE ring lives in
                // an empty hex, so it sits just above the table instead.
                float ringY = isMove ? Lift * 0.5f : RingHeight;
                SetRing(ring, hexSize * (isMove ? 0.80f : 0.90f), style.ringWidth * hexSize,
                    style.color, true, ringY);
                SetRing(innerRing, hexSize * 0.66f, style.ringWidth * hexSize * 0.8f,
                    style.color, style.doubleRing, RingHeight);

                SetBrackets(style.brackets, style.ringWidth * hexSize * 1.1f, style.color);
                SetFlag(style.extra, style.ringWidth * hexSize * 1.1f, style.color);
                SetArrow(isMove, world, from, hexSize, style.ringWidth * hexSize * 1.6f, style.color);

                label.text = marker.Label;
                label.color = style.color;
                label.fontSize = isMove ? 0.95f : 1.0f;

                // A MOVE label sits in the half of its hex AWAY from the arrow's
                // tail, so the arrow and the words never cross.
                float side = 1f;
                if (isMove && from.HasValue && (world.z - from.Value.z) < -0.1f) side = -1f;
                return PlaceLabel(isMove, side, world, hexSize, tableY, cardRects, placedLabels,
                    otherReticules, out shown);
            }

            private Rect PlaceLabel(
                bool isMove, float side, Vector3 world, float hexSize, float tableY,
                List<Rect> cardRects, List<Rect> placedLabels, List<Rect> otherReticules, out bool shown)
            {
                var size = label.GetPreferredValues(label.text);
                float w = size.x + 0.08f;
                float h = Mathf.Max(0.10f, size.y * 0.75f) + 0.05f;

                // Candidate centres, relative to the space, in preference
                // order. A MOVE label stays inside its own (empty) hex; every
                // other label goes BESIDE its card — clear of its own ring
                // first, toward the viewer first.
                float clear = hexSize * 0.92f + 0.02f;          // beyond the card's own ring
                float near = CardFootprintHalf + 0.03f;          // just beyond the card
                Vector2[] offsets = isMove
                    ? new[]
                    {
                        new Vector2(0f, side * hexSize * 0.37f), new Vector2(0f, -side * hexSize * 0.37f),
                    }
                    : new[]
                    {
                        new Vector2(0f, -(clear + h * 0.5f)), new Vector2(0f, clear + h * 0.5f),
                        new Vector2(0f, -(near + h * 0.5f)), new Vector2(0f, near + h * 0.5f),
                        new Vector2(-(near + w * 0.5f), 0f), new Vector2(near + w * 0.5f, 0f),
                        new Vector2(0f, -(clear + h * 1.5f)), new Vector2(0f, clear + h * 1.5f),
                        new Vector2(-(near + w * 0.5f), -(near + h * 0.5f)),
                        new Vector2(near + w * 0.5f, -(near + h * 0.5f)),
                        new Vector2(-(near + w * 0.5f), near + h * 0.5f),
                        new Vector2(near + w * 0.5f, near + h * 0.5f),
                    };

                // Hard rule: never on a card, never on another label. Soft
                // preference: not across another reticule.
                Rect best = default;
                float bestSoft = float.MaxValue;
                bool found = false;
                for (int i = 0; i < offsets.Length; i++)
                {
                    var c = new Vector2(world.x + offsets[i].x, world.z + offsets[i].y);
                    var r = new Rect(c.x - w * 0.5f, c.y - h * 0.5f, w, h);
                    if (OverlapArea(r, cardRects) > 0f || OverlapArea(r, placedLabels) > 0f) continue;
                    float soft = OverlapArea(r, otherReticules);
                    if (found && soft >= bestSoft) continue;
                    found = true;
                    bestSoft = soft;
                    best = r;
                    if (soft <= 0f) break;
                }

                shown = found;
                label.gameObject.SetActive(found);
                plate.SetActive(found);
                if (!found) return Rect.zero;

                label.transform.position = new Vector3(best.center.x, tableY + TextHeight, best.center.y);
                plate.transform.position = new Vector3(best.center.x, tableY + PlateHeight, best.center.y);
                plate.transform.rotation = Quaternion.identity;
                plate.transform.localScale = new Vector3(best.width, 1f, best.height);
                return best;
            }

            private static float OverlapArea(Rect r, List<Rect> others)
            {
                float total = 0f;
                for (int i = 0; i < others.Count; i++)
                {
                    float x = Mathf.Min(r.xMax, others[i].xMax) - Mathf.Max(r.xMin, others[i].xMin);
                    float y = Mathf.Min(r.yMax, others[i].yMax) - Mathf.Max(r.yMin, others[i].yMin);
                    if (x > 0f && y > 0f) total += x * y;
                }
                return total;
            }

            private static void SetRing(
                LineRenderer lr, float radius, float width, Color color, bool enabled, float localY)
            {
                lr.gameObject.SetActive(enabled);
                if (!enabled) return;
                Paint(lr, width, color);
                lr.positionCount = 6;
                lr.loop = true;
                lr.transform.localPosition = new Vector3(0f, localY, 0f);
                for (int i = 0; i < 6; i++)
                {
                    float a = Mathf.Deg2Rad * (90f + i * 60f);
                    lr.SetPosition(i, new Vector3(
                        Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
                }
            }

            /// Four L-shaped brackets just outside the card's footprint
            /// corners — the "target lock" — drawn below the table.
            private void SetBrackets(bool enabled, float width, Color color)
            {
                for (int b = 0; b < 4; b++)
                {
                    var lr = brackets[b];
                    lr.gameObject.SetActive(enabled);
                    if (!enabled) continue;
                    Paint(lr, width, color);
                    lr.loop = false;
                    lr.positionCount = 3;
                    lr.transform.localPosition = new Vector3(0f, BracketHeight, 0f);
                    float sx = (b == 0 || b == 3) ? 1f : -1f;
                    float sz = (b < 2) ? 1f : -1f;
                    var corner = new Vector3(sx * BracketCorner, 0f, sz * BracketCorner);
                    lr.SetPosition(0, corner - new Vector3(sx * BracketArm, 0f, 0f));
                    lr.SetPosition(1, corner);
                    lr.SetPosition(2, corner - new Vector3(0f, 0f, sz * BracketArm));
                }
            }

            /// The neutral dash / confused bar: drawn beside the card, just
            /// inside its right-hand brackets, below the table.
            private void SetFlag(ExtraMark kind, float width, Color color)
            {
                bool enabled = kind != ExtraMark.None;
                flag.gameObject.SetActive(enabled);
                if (!enabled) return;
                Paint(flag, width, color);
                flag.loop = false;
                flag.positionCount = 2;
                flag.transform.localPosition = new Vector3(0f, BracketHeight, 0f);
                float x = BracketCorner + 0.02f;
                float half = kind == ExtraMark.VerticalBar ? 0.30f : 0.08f;
                flag.SetPosition(0, new Vector3(x, 0f, -half));
                flag.SetPosition(1, new Vector3(x, 0f, half));
            }

            /// The MOVE arrow: from the hex edge nearest the stepping card,
            /// pointing into this EMPTY hex — so it may sit above the table.
            private void SetArrow(bool enabled, Vector3 world, Vector3? from, float hexSize,
                float width, Color color)
            {
                arrowShaft.gameObject.SetActive(enabled);
                arrowHead.gameObject.SetActive(enabled);
                if (!enabled) return;

                var dir = Vector3.forward;
                if (from.HasValue)
                {
                    var d = world - from.Value;
                    d.y = 0f;
                    if (d.sqrMagnitude > 1e-6f) dir = d.normalized;
                }
                var side = new Vector3(dir.z, 0f, -dir.x);
                var up = new Vector3(0f, Lift * 0.5f, 0f);
                var tail = -dir * hexSize * 0.46f + up;
                var tip = dir * hexSize * 0.04f + up;

                Paint(arrowShaft, width, color);
                arrowShaft.loop = false;
                arrowShaft.positionCount = 2;
                arrowShaft.transform.localPosition = Vector3.zero;
                arrowShaft.SetPosition(0, tail);
                arrowShaft.SetPosition(1, tip);

                Paint(arrowHead, width, color);
                arrowHead.loop = false;
                arrowHead.positionCount = 3;
                arrowHead.transform.localPosition = Vector3.zero;
                float head = hexSize * 0.22f;
                arrowHead.SetPosition(0, tip - dir * head + side * head * 0.8f);
                arrowHead.SetPosition(1, tip);
                arrowHead.SetPosition(2, tip - dir * head - side * head * 0.8f);
            }

            /// Width and colour. The colour goes through the MATERIAL: URP
            /// Unlit ignores LineRenderer vertex colours, which is why v8's
            /// rings all drew white whatever colour they were given.
            private static void Paint(LineRenderer lr, float width, Color color)
            {
                lr.startWidth = width;
                lr.endWidth = width;
                lr.startColor = color;
                lr.endColor = color;
                if (lr.sharedMaterial != null) lr.sharedMaterial.color = color;
            }

            private enum ExtraMark { None, VerticalBar, Dash }

            private readonly struct Style
            {
                public readonly float ringWidth;
                public readonly bool doubleRing;
                public readonly bool brackets;
                public readonly ExtraMark extra;
                public readonly Color color;
                public Style(float ringWidth, bool doubleRing, bool brackets, ExtraMark extra, Color color)
                {
                    this.ringWidth = ringWidth;
                    this.doubleRing = doubleRing;
                    this.brackets = brackets;
                    this.extra = extra;
                    this.color = color;
                }
            }

            private static Style StyleFor(LedgeMarkerKind kind)
            {
                switch (kind)
                {
                    case LedgeMarkerKind.SourceWithMove:
                        return new Style(0.070f, true, false, ExtraMark.None,
                            new Color(1f, 0.92f, 0.35f));
                    case LedgeMarkerKind.Source:
                        return new Style(0.035f, false, false, ExtraMark.None,
                            new Color(1f, 0.92f, 0.35f));
                    case LedgeMarkerKind.Attack:
                        return new Style(0.050f, false, true, ExtraMark.None,
                            new Color(1f, 0.38f, 0.33f));
                    case LedgeMarkerKind.AttackNeutral:
                        return new Style(0.050f, false, true, ExtraMark.Dash,
                            new Color(0.75f, 0.80f, 0.95f));
                    case LedgeMarkerKind.AttackConfusedAlly:
                        return new Style(0.050f, false, true, ExtraMark.VerticalBar,
                            new Color(1f, 0.62f, 0.95f));
                    case LedgeMarkerKind.Move:
                        return new Style(0.030f, false, false, ExtraMark.None,
                            new Color(0.35f, 0.92f, 1f));
                    default:
                        return new Style(0.012f, false, false, ExtraMark.None,
                            new Color(0.55f, 0.58f, 0.62f));
                }
            }
        }
    }
}
