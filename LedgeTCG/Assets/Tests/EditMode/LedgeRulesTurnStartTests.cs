using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Coverage for the draw-at-turn-start ritual. StartMatch fires
    /// the initial draw for the active player; ApplyPass fires a draw
    /// for each player that enters CardPlacement via turn rotation.
    /// Empty decks are graceful no-ops — fatigue is deferred.
    public class LedgeRulesTurnStartTests
    {
        private static LedgeGameState TwoPlayerState()
        {
            var s = new LedgeGameState();
            s.AddPlayer(new LedgePlayer(0, "Alice"));
            s.AddPlayer(new LedgePlayer(1, "Bob"));
            s.AddZone(new LedgeZone(0, 0, 3, 3));
            s.AddZone(new LedgeZone(1, 1, 3, 3));
            return s;
        }

        [Test]
        public void StartMatch_draws_one_for_active_player_during_CardPlacement()
        {
            var s = TwoPlayerState();
            s.Players[0].Deck.Add(new LedgeCardId(10));
            s.Players[0].Deck.Add(new LedgeCardId(11));

            LedgeRules.StartMatch(s);

            Assert.AreEqual(1, s.Players[0].Hand.Count);
            Assert.AreEqual(new LedgeCardId(10), s.Players[0].Hand[0]);
            Assert.AreEqual(1, s.Players[0].Deck.Count);
            Assert.AreEqual(0, s.Players[1].Hand.Count);
        }

        [Test]
        public void StartMatch_skips_draw_when_starting_in_EnergyPlacement()
        {
            // Scenarios that seed the state mid-turn shouldn't receive
            // a spurious draw for a CP step that already happened.
            var s = TwoPlayerState();
            s.Players[0].Deck.Add(new LedgeCardId(10));
            s.SetTurnStep(LedgeTurnStep.EnergyPlacement);

            LedgeRules.StartMatch(s);

            Assert.AreEqual(0, s.Players[0].Hand.Count);
            Assert.AreEqual(1, s.Players[0].Deck.Count);
        }

        [Test]
        public void StartMatch_empty_deck_is_silent_noop()
        {
            var s = TwoPlayerState();
            Assert.DoesNotThrow(() => LedgeRules.StartMatch(s));
            Assert.AreEqual(0, s.Players[0].Hand.Count);
        }

        [Test]
        public void StartMatch_throws_on_null_state()
        {
            Assert.Throws<ArgumentNullException>(() => LedgeRules.StartMatch(null));
        }

        [Test]
        public void StartMatch_is_noop_when_game_is_over()
        {
            var s = TwoPlayerState();
            s.Players[0].Deck.Add(new LedgeCardId(10));
            s.SetWinner(1);

            LedgeRules.StartMatch(s);

            Assert.AreEqual(0, s.Players[0].Hand.Count);
        }

        [Test]
        public void Pass_Execution_to_CP_draws_for_new_active_player()
        {
            var s = TwoPlayerState();
            s.Players[1].Deck.Add(new LedgeCardId(20));
            s.Players[1].Deck.Add(new LedgeCardId(21));

            // Alice: CP → EP → Execution → CP (rotates to Bob, Bob draws)
            for (int i = 0; i < 3; i++) LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.AreEqual(1, s.ActivePlayerIndex);
            Assert.AreEqual(1, s.Players[1].Hand.Count);
            Assert.AreEqual(new LedgeCardId(20), s.Players[1].Hand[0]);
        }

        [Test]
        public void Draw_fires_only_on_the_rotation_into_CardPlacement()
        {
            // Guard against the extra step handing out an extra draw.
            var s = TwoPlayerState();
            s.Players[1].Deck.Add(new LedgeCardId(20));
            s.Players[1].Deck.Add(new LedgeCardId(21));

            LedgeRules.Apply(s, new LedgePassAction(0)); // CP → EP
            Assert.AreEqual(0, s.Players[1].Hand.Count);
            LedgeRules.Apply(s, new LedgePassAction(0)); // EP → Execution
            Assert.AreEqual(0, s.Players[1].Hand.Count, "Execution entry must not draw");
            LedgeRules.Apply(s, new LedgePassAction(0)); // Execution → rotate
            Assert.AreEqual(1, s.Players[1].Hand.Count);
        }

        [Test]
        public void Pass_Execution_to_CP_with_empty_deck_is_silent_noop()
        {
            var s = TwoPlayerState();
            for (int i = 0; i < 3; i++) LedgeRules.Apply(s, new LedgePassAction(0));

            Assert.AreEqual(1, s.ActivePlayerIndex);
            Assert.AreEqual(0, s.Players[1].Hand.Count);
        }

        [Test]
        public void Full_turn_cycle_draws_once_per_player()
        {
            var s = TwoPlayerState();
            s.Players[0].Deck.Add(new LedgeCardId(10));
            s.Players[0].Deck.Add(new LedgeCardId(11));
            s.Players[1].Deck.Add(new LedgeCardId(20));
            s.Players[1].Deck.Add(new LedgeCardId(21));

            LedgeRules.StartMatch(s);
            // Alice's turn 0: CP → EP → Execution → rotation to Bob (Bob draws)
            for (int i = 0; i < 3; i++) LedgeRules.Apply(s, new LedgePassAction(0));
            // Bob's turn 0: CP → EP → Execution → rotation to Alice (Alice draws again)
            for (int i = 0; i < 3; i++) LedgeRules.Apply(s, new LedgePassAction(1));

            Assert.AreEqual(2, s.Players[0].Hand.Count);
            Assert.AreEqual(1, s.Players[1].Hand.Count);
            Assert.AreEqual(1, s.TurnNumber);
            Assert.AreEqual(0, s.ActivePlayerIndex);
        }
    }
}
