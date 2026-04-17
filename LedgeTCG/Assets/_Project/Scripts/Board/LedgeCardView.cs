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
        public const float WidthUnits = 0.7f;
        public const float HeightUnits = 1.0f;

        public LedgeCardId Id { get; private set; }

        private TextMeshPro nameLabel;
        private LedgeCardFaceRenderer faceRenderer;
        private Coroutine activeTween;
        private readonly List<Material> ownedMaterials = new();

        public void Build(LedgeCardId id, LedgeCard data)
        {
            Id = id;
            var shader = Shader.Find("Universal Render Pipeline/Unlit");

            var faceColor = data != null ? ToneToColor(data.primaryTone) : new Color(0.6f, 0.6f, 0.6f);
            var backColor = data != null ? ToneToColor(data.secondaryTone) : new Color(0.2f, 0.2f, 0.25f);

            BuildFaceQuad("Face", Quaternion.FromToRotation(Vector3.forward, Vector3.up),
                new Vector3(0f, 0.001f, 0f), faceColor, shader);
            BuildFaceQuad("Back", Quaternion.FromToRotation(Vector3.forward, Vector3.down),
                new Vector3(0f, -0.001f, 0f), backColor, shader);

            if (data != null && !string.IsNullOrEmpty(data.bakedHtml))
            {
                faceRenderer = gameObject.AddComponent<LedgeCardFaceRenderer>();
                faceRenderer.Render(data.bakedHtml, data.art);
                return;
            }

            var labelGo = new GameObject("NameLabel");
            labelGo.transform.SetParent(transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 0.002f, 0f);
            labelGo.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, Vector3.up);
            nameLabel = labelGo.AddComponent<TextMeshPro>();
            nameLabel.alignment = TextAlignmentOptions.Center;
            nameLabel.enableAutoSizing = true;
            nameLabel.fontSizeMin = 0.3f;
            nameLabel.fontSizeMax = 2.5f;
            nameLabel.rectTransform.sizeDelta = new Vector2(WidthUnits * 0.9f, HeightUnits * 0.9f);
            nameLabel.color = Color.white;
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
            var mat = new Material(shader) { color = color };
            ownedMaterials.Add(mat);
            quad.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }
    }
}
