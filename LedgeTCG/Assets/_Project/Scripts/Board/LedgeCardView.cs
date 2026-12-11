using System.Collections;
using System.Collections.Generic;
using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.UI;
using TMPro;
using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Placeholder card visual for M2a: a thin face+back pair of quads with
    /// a TMP_Text name label, all built at runtime. Position and rotation are
    /// set by callers via SnapTo/AnimateTo; this view does not read state.
    public sealed class LedgeCardView : MonoBehaviour
    {
        /// Card footprint in world units.
        ///
        /// SIZED TO THE HEX PITCH, which the old 0.7 x 1.0 was not. With
        /// HexSize 0.6 the odd-r row pitch is 1.5 * 0.6 = 0.90, so a 1.0-tall
        /// card overhung its own row by 11% and visibly overlapped the card
        /// behind it. That was tolerable on a 3x3 board and is not on a
        /// 7-row one, where six such overlaps stack up per column.
        ///
        /// 0.78 x 0.80 fits both pitches with margin (width 75% of the 1.039
        /// column pitch, height 89% of the 0.90 row pitch) while staying as
        /// large as possible, because card size is what makes the name label
        /// legible on the bigger board.
        public const float WidthUnits = 0.78f;
        public const float HeightUnits = 0.80f;

        /// Face colour of a card with no authored data (the grey placeholder).
        public static readonly Color PlaceholderFaceColor = new(0.6f, 0.6f, 0.6f);

        /// WCAG relative-luminance crossover: above it, black text has more
        /// contrast against the face than white text does
        /// ((L + 0.05) / 0.05 > 1.05 / (L + 0.05)  <=>  L > ~0.179).
        public const float BlackTextLuminanceThreshold = 0.179f;

        public LedgeCardId Id { get; private set; }

        /// The colour of the visible top face, as built.
        public Color FaceColor { get; private set; }

        /// The card-name label (null when the baked-HTML face renderer is in
        /// use instead). Exposed read-only so a test or the smoke run can
        /// assert the colour actually resolved on screen.
        public TextMeshPro NameLabel => nameLabel;

        private TextMeshPro nameLabel;
        private LedgeCardFaceRenderer faceRenderer;
        private LedgeCardCounterView counters;

        /// v10: this card's energy, drawn as board-game counters on its own
        /// bare strip (LedgeCardCounterView). Never null after Build.
        public LedgeCardCounterView Counters => counters;

        /// v10: redraw this card's counters from its own TokenStack.
        public void RefreshCounters(TokenStack energy)
        {
            if (counters == null) BuildCounters();
            counters.Refresh(energy);
        }

        private void BuildCounters()
        {
            var go = new GameObject("Counters");
            go.transform.SetParent(transform, false);
            counters = go.AddComponent<LedgeCardCounterView>();
            counters.Build();
        }
        private Coroutine activeTween;
        private readonly List<Material> ownedMaterials = new();

        public void Build(LedgeCardId id, LedgeCard data)
        {
            Id = id;
            var shader = LedgeShaderFallback.ResolveUnlit();

            var faceColor = FaceColorFor(data);
            var backColor = data != null ? ToneToColor(data.secondaryTone) : new Color(0.2f, 0.2f, 0.25f);
            FaceColor = faceColor;

            // Unity's Quad primitive faces its local -Z. "Face" must therefore
            // take the rotation whose local -Z points UP at the overhead
            // camera, which is FromToRotation(forward, down) == Euler(90,0,0).
            //
            // These two were SWAPPED before: "Face" got (forward -> up), which
            // aims the quad's normal at the table, and "Back" got
            // (forward -> down), which aims the BACK colour at the player. The
            // result was that the visible top of every card was the back tone
            // (secondaryTone) with the name label floating over it. Same
            // misconception as the mirrored text, one layer down.
            BuildFaceQuad("Face", LedgeWorldTextOrientation.Flat,
                new Vector3(0f, 0.001f, 0f), faceColor, shader);
            BuildFaceQuad("Back", Quaternion.FromToRotation(Vector3.forward, Vector3.up),
                new Vector3(0f, -0.001f, 0f), backColor, shader);
            BuildCounters();

            if (data != null && !string.IsNullOrEmpty(data.bakedHtml))
            {
                faceRenderer = gameObject.AddComponent<LedgeCardFaceRenderer>();
                faceRenderer.Render(data.bakedHtml, data.art);
                return;
            }

            var labelGo = new GameObject("NameLabel");
            labelGo.transform.SetParent(transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 0.002f, 0f);
            labelGo.transform.localRotation = LedgeWorldTextOrientation.Flat;
            nameLabel = labelGo.AddComponent<TextMeshPro>();
            nameLabel.alignment = TextAlignmentOptions.Center;
            nameLabel.enableAutoSizing = true;
            // fontSizeMin raised from 0.3: on a 7x7 board the far rows are
            // ~30px tall on screen, and autosizing was free to shrink a long
            // card name to an unreadable 0.3 world units to make it fit. A
            // clipped-but-legible name beats a complete-but-illegible one for
            // a playtest whose whole point is identifying cards.
            nameLabel.fontSizeMin = 0.9f;
            nameLabel.fontSizeMax = 2.5f;
            nameLabel.rectTransform.sizeDelta = new Vector2(WidthUnits * 0.92f, HeightUnits * 0.92f);
            // v5: contrast with the face instead of hard-coded white. Every
            // imported card is Light-toned (a cream face), where white text
            // all but vanished — Lake's "change the card text to black if the
            // cards are going to be so lightly colored". A Dark-toned face
            // still gets white, so the rule cannot make a dark card illegible.
            // The colour belongs to the card, not to its state: selecting,
            // targeting or zooming never touches it, in either zone.
            nameLabel.color = LabelColorFor(faceColor);
            nameLabel.text = data != null && !string.IsNullOrEmpty(data.displayName)
                ? data.displayName : $"Card {id.Value}";
        }

        public void SetName(string text)
        {
            if (nameLabel != null) nameLabel.text = text;
        }

        public void SnapTo(Vector3 worldPos, Quaternion worldRot)
        {
            StopActiveTween();
            transform.SetPositionAndRotation(worldPos, worldRot);
        }

        public void AnimateTo(Vector3 worldPos, Quaternion worldRot, float duration)
        {
            StopActiveTween();
            if (duration <= 0f)
            {
                transform.SetPositionAndRotation(worldPos, worldRot);
                return;
            }
            Vector3 fromP = transform.position;
            Quaternion fromR = transform.rotation;
            activeTween = StartCoroutine(TweenRoutine(fromP, fromR, worldPos, worldRot, duration));
        }

        private IEnumerator TweenRoutine(Vector3 fromP, Quaternion fromR, Vector3 toP, Quaternion toR, float duration)
        {
            var inner = LedgeTween.Normalized(duration, t =>
            {
                transform.position = Vector3.Lerp(fromP, toP, t);
                transform.rotation = Quaternion.Slerp(fromR, toR, t);
            });
            while (inner.MoveNext()) yield return inner.Current;
            activeTween = null;
        }

        private void StopActiveTween()
        {
            if (activeTween != null)
            {
                StopCoroutine(activeTween);
                activeTween = null;
            }
        }

        private void OnDestroy()
        {
            foreach (var mat in ownedMaterials)
                if (mat != null) Destroy(mat);
            ownedMaterials.Clear();
        }

        /// The visible face colour for `data` (the placeholder grey for null).
        public static Color FaceColorFor(LedgeCard data) =>
            data != null ? ToneToColor(data.primaryTone) : PlaceholderFaceColor;

        /// Text colour for anything printed ON a face of colour `face`:
        /// black on light faces, white on dark ones, whichever has the higher
        /// WCAG contrast ratio.
        public static Color LabelColorFor(Color face) =>
            RelativeLuminance(face) > BlackTextLuminanceThreshold ? Color.black : Color.white;

        /// WCAG 2.x relative luminance of an sRGB colour.
        public static float RelativeLuminance(Color c) =>
            0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b);

        private static float Linear(float channel) =>
            channel <= 0.04045f ? channel / 12.92f : Mathf.Pow((channel + 0.055f) / 1.055f, 2.4f);

        private static Color ToneToColor(Tone tone) => tone switch
        {
            Tone.Light => new Color(0.92f, 0.90f, 0.82f),
            Tone.Dark => new Color(0.18f, 0.18f, 0.22f),
            _ => new Color(0.5f, 0.5f, 0.5f),
        };

        private void BuildFaceQuad(string childName, Quaternion rotation, Vector3 offset, Color color, Shader shader)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = childName;
            quad.transform.SetParent(transform, false);
            quad.transform.localRotation = rotation;
            quad.transform.localPosition = offset;
            quad.transform.localScale = new Vector3(WidthUnits, HeightUnits, 1f);
            Destroy(quad.GetComponent<Collider>());
            if (shader == null)
            {
                Debug.LogWarning($"[LedgeCardView] No usable unlit shader; '{childName}' "
                                 + "will render with Unity's default material.");
            }
            else
            {
                var mat = new Material(shader) { color = color };
                ownedMaterials.Add(mat);
                quad.GetComponent<MeshRenderer>().sharedMaterial = mat;
            }
        }
    }
}
