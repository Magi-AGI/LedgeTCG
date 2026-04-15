using Magi.LedgeBoardGame.Models;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeDataAssetTests
    {
        private sealed class TestEffect : LedgeEffect { }
        private sealed class TestCondition : LedgeCondition { }

        [Test]
        public void LedgeCard_CreateInstance_initializes_empty_keyword_list()
        {
            var card = ScriptableObject.CreateInstance<LedgeCard>();
            Assert.IsNotNull(card.keywords);
            Assert.IsEmpty(card.keywords);
            Object.DestroyImmediate(card);
        }

        [Test]
        public void LedgeCard_fields_round_trip_through_assignment()
        {
            var card = ScriptableObject.CreateInstance<LedgeCard>();
            card.displayName = "Ember Sprite";
            card.primaryTone = Tone.Dark;
            card.secondaryTone = Tone.Light;
            card.scale = 2;
            card.wikiHash = "abc123";

            Assert.AreEqual("Ember Sprite", card.displayName);
            Assert.AreEqual(Tone.Dark, card.primaryTone);
            Assert.AreEqual(Tone.Light, card.secondaryTone);
            Assert.AreEqual(2, card.scale);
            Assert.AreEqual("abc123", card.wikiHash);

            Object.DestroyImmediate(card);
        }

        [Test]
        public void LedgeKeyword_CreateInstance_initializes_empty_lists()
        {
            var kw = ScriptableObject.CreateInstance<LedgeKeyword>();
            Assert.IsNotNull(kw.effects);
            Assert.IsNotNull(kw.conditions);
            Assert.IsNotNull(kw.composedOf);
            Assert.IsEmpty(kw.effects);
            Assert.IsEmpty(kw.conditions);
            Assert.IsEmpty(kw.composedOf);
            Object.DestroyImmediate(kw);
        }

        [Test]
        public void LedgeKeyword_composedOf_holds_child_keywords()
        {
            var inPrefix = ScriptableObject.CreateInstance<LedgeKeyword>();
            inPrefix.displayName = "In";
            var flameSuffix = ScriptableObject.CreateInstance<LedgeKeyword>();
            flameSuffix.displayName = "flame";

            var inFlame = ScriptableObject.CreateInstance<LedgeKeyword>();
            inFlame.displayName = "In-flame";
            inFlame.composedOf.Add(inPrefix);
            inFlame.composedOf.Add(flameSuffix);

            Assert.AreEqual(2, inFlame.composedOf.Count);
            Assert.AreEqual("In", inFlame.composedOf[0].displayName);
            Assert.AreEqual("flame", inFlame.composedOf[1].displayName);

            Object.DestroyImmediate(inFlame);
            Object.DestroyImmediate(inPrefix);
            Object.DestroyImmediate(flameSuffix);
        }

        [Test]
        public void LedgeKeyword_accepts_effects_via_abstract_slot()
        {
            var kw = ScriptableObject.CreateInstance<LedgeKeyword>();
            var effect = ScriptableObject.CreateInstance<TestEffect>();
            kw.effects.Add(effect);
            Assert.AreEqual(1, kw.effects.Count);
            Assert.AreSame(effect, kw.effects[0]);
            Object.DestroyImmediate(kw);
            Object.DestroyImmediate(effect);
        }

        [Test]
        public void LedgeKeyword_accepts_conditions_via_abstract_slot()
        {
            var kw = ScriptableObject.CreateInstance<LedgeKeyword>();
            var condition = ScriptableObject.CreateInstance<TestCondition>();
            kw.conditions.Add(condition);
            Assert.AreEqual(1, kw.conditions.Count);
            Assert.AreSame(condition, kw.conditions[0]);
            Object.DestroyImmediate(kw);
            Object.DestroyImmediate(condition);
        }

        [Test]
        public void LedgeCard_keywords_list_holds_keyword_refs()
        {
            var card = ScriptableObject.CreateInstance<LedgeCard>();
            var kw = ScriptableObject.CreateInstance<LedgeKeyword>();
            kw.displayName = "Bloom";
            card.keywords.Add(kw);

            Assert.AreEqual(1, card.keywords.Count);
            Assert.AreEqual("Bloom", card.keywords[0].displayName);

            Object.DestroyImmediate(card);
            Object.DestroyImmediate(kw);
        }
    }
}
