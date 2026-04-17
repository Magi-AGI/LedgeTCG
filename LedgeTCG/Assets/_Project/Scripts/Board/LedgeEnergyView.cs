using Magi.LedgeBoardGame.Models;
using TMPro;
using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Per-space energy token glyph for M2a: a floating TMP label that
    /// summarizes the TokenStack on a LedgeHexSpace and parks itself above
    /// the card stack using LedgeHexLayout.GetStackHeight. Hidden when the
    /// energy stack is empty. Like the other views, holds no state — callers
    /// invoke Refresh whenever the underlying TokenStack or card stack changes.
    public sealed class LedgeEnergyView : MonoBehaviour
    {
        public const float Padding = 0.04f;
        public const float LabelSize = 0.35f;

        private TextMeshPro label;

        public void Build()
        {
            var labelGo = new GameObject("EnergyLabel");
            labelGo.transform.SetParent(transform, false);
            labelGo.transform.localPosition = Vector3.zero;
            labelGo.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, Vector3.up);
            label = labelGo.AddComponent<TextMeshPro>();
            label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true;
            label.fontSizeMin = 0.2f;
            label.fontSizeMax = 1.2f;
            label.rectTransform.sizeDelta = new Vector2(LabelSize, LabelSize);
            label.color = new Color(0.6f, 0.9f, 1f);
            gameObject.SetActive(false);
        }

        public void Refresh(TokenStack energy, float stackHeight)
        {
            if (energy == null || energy.IsEmpty)
            {
                gameObject.SetActive(false);
                return;
            }
            gameObject.SetActive(true);
            transform.localPosition = new Vector3(0f, stackHeight + Padding, 0f);
            label.text = energy.ToString();
        }
    }
}
