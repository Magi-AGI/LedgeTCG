using System;
using System.Collections.Generic;
using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Authored starting state for demo scenes and integration-test fixtures.
    /// The scenario is deterministic: applying it to a fresh LedgeGameState
    /// yields an identical state every time, so designer-control scenes and
    /// recorded demo videos reproduce bit-for-bit. Bootstrapping is handled
    /// by LedgeScenarioBuilder; this SO is pure data.
    [CreateAssetMenu(fileName = "Scenario", menuName = "LedgeTCG/Scenario")]
    public sealed class LedgeScenario : ScriptableObject
    {
        public string displayName;
        [TextArea] public string description;

        [Header("RNG")]
        [Tooltip("Seeds LedgeGameState.Rng so scripted shuffles and future chance effects are reproducible.")]
        public ulong initialRngSeed;

        [Header("Turn")]
        public int startingTurnNumber;
        public LedgeTurnStep startingTurnStep = LedgeTurnStep.CardPlacement;
        public int startingActivePlayer;

        [Header("Grid")]
        [Min(1)] public int zoneWidth = 3;
        [Min(1)] public int zoneHeight = 3;

        [Header("Encounter")]
        [Tooltip("The encounter owns the scale (CP004 decision #5). One energy counter is worth "
                 + "10^encounterScale against a card's printed threshold, so a Scale-3 encounter "
                 + "makes one counter worth 1000. Scale is never derived from card data. "
                 + "Escalation is modelled as moving to a higher-scale encounter.")]
        [Min(0)] public int encounterScale;

        [Header("Players (one zone each, in order)")]
        public List<PlayerConfig> players = new();

        [Header("Pre-placed cards on grid")]
        public List<PrePlacedCard> prePlaced = new();

        [Serializable]
        public sealed class PlayerConfig
        {
            public string displayName;
            [Tooltip("Optional; leave null to opt this player out of the Core-card win condition.")]
            public LedgeCard coreCard;
            [Tooltip("Deck order is preserved verbatim — the bootstrapper does not shuffle.")]
            public List<LedgeCard> deckList = new();
            [Tooltip("Forces these cards into hand at setup, bypassing the opening-draw flow.")]
            public List<LedgeCard> startingHand = new();
        }

        [Serializable]
        public sealed class PrePlacedCard
        {
            public LedgeCard card;
            [Tooltip("Player who owns this card. Used to register the core-card mapping when card == that player's coreCard.")]
            public int ownerIndex;
            public int zoneId;
            public int spaceId;
            public LedgeOrientation orientation = LedgeOrientation.FaceDownUpright;
        }
    }
}
