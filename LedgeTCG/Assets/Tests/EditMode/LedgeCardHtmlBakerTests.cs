using System.Collections.Generic;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeCardHtmlBakerTests
    {
        // ---------- ParseValueSuffix ----------

        [TestCase("42", 42.0)]
        [TestCase("1K", 1e3)]
        [TestCase("1.5k", 1.5e3)]
        [TestCase("2M", 2e6)]
        [TestCase("3b", 3e9)]
        [TestCase("4T", 4e12)]
        [TestCase(" 7 K ", 7e3)]
        [TestCase("0.5M", 5e5)]
        public void ParseValueSuffix_valid(string raw, double expected)
        {
            var v = LedgeCardHtmlBaker.ParseValueSuffix(raw);
            Assert.IsTrue(v.HasValue);
            Assert.AreEqual(expected, v.Value, 1e-6);
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("abc")]
        [TestCase("1X")]
        [TestCase("-1K")]
        public void ParseValueSuffix_invalid_returns_null(string raw)
        {
            Assert.IsNull(LedgeCardHtmlBaker.ParseValueSuffix(raw));
        }

        // ---------- RenderNotation ----------

        [TestCase(0.0, "0")]
        [TestCase(42.0, "42")]
        [TestCase(999.0, "999")]
        [TestCase(1000.0, "1K")]
        [TestCase(1500.0, "1.5K")]
        [TestCase(1_000_000.0, "1M")]
        [TestCase(2_500_000.0, "2.5M")]
        [TestCase(1e9, "1B")]
        [TestCase(1e12, "1T")]
        public void RenderNotation_formats_by_magnitude(double n, string expected)
        {
            Assert.AreEqual(expected, LedgeCardHtmlBaker.RenderNotation(n));
        }

        // ---------- ComputeScale / ComputeScaleValue ----------

        [TestCase(0.0, 0)]
        [TestCase(-5.0, 0)]
        [TestCase(1.0, 0)]
        [TestCase(10.0, 1)]
        [TestCase(100.0, 2)]
        [TestCase(1000.0, 3)]
        [TestCase(1_500_000.0, 6)]
        public void ComputeScale_uses_rounded_log10(double value, int expected)
        {
            Assert.AreEqual(expected, LedgeCardHtmlBaker.ComputeScale(value));
        }

        [Test]
        public void ComputeScale_null_returns_zero()
        {
            Assert.AreEqual(0, LedgeCardHtmlBaker.ComputeScale(null));
        }

        [Test]
        public void ComputeScaleValue_round_trips_scale_to_notation()
        {
            Assert.AreEqual("1", LedgeCardHtmlBaker.ComputeScaleValue(0));
            Assert.AreEqual("1K", LedgeCardHtmlBaker.ComputeScaleValue(3));
            Assert.AreEqual("1M", LedgeCardHtmlBaker.ComputeScaleValue(6));
            Assert.AreEqual("1B", LedgeCardHtmlBaker.ComputeScaleValue(9));
            Assert.AreEqual("1T", LedgeCardHtmlBaker.ComputeScaleValue(12));
        }

        // ---------- SubstituteRulesVariables ----------

        [Test]
        public void SubstituteRulesVariables_replaces_known_keys()
        {
            var vars = new Dictionary<string, string> { { "ec", "5" }, { "dv", "3" } };
            var result = LedgeCardHtmlBaker.SubstituteRulesVariables("cost %ec% deals %dv%", vars);
            Assert.AreEqual("cost 5 deals 3", result);
        }

        [Test]
        public void SubstituteRulesVariables_leaves_unknown_keys_intact()
        {
            var vars = new Dictionary<string, string> { { "ec", "5" } };
            Assert.AreEqual("%foo% and 5", LedgeCardHtmlBaker.SubstituteRulesVariables("%foo% and %ec%", vars));
        }

        [Test]
        public void SubstituteRulesVariables_short_circuits_on_empty_or_null_input()
        {
            var vars = new Dictionary<string, string> { { "ec", "5" } };
            Assert.AreEqual("", LedgeCardHtmlBaker.SubstituteRulesVariables("", vars));
            Assert.IsNull(LedgeCardHtmlBaker.SubstituteRulesVariables(null, vars));
            Assert.AreEqual("%ec%", LedgeCardHtmlBaker.SubstituteRulesVariables("%ec%", null));
        }

        // ---------- SortColorNames ----------

        [Test]
        public void SortColorNames_sorts_by_wheel_order()
        {
            var result = LedgeCardHtmlBaker.SortColorNames(new[] { "yun", "rha", "wim" });
            CollectionAssert.AreEqual(new[] { "rha", "wim", "yun" }, result);
        }

        [Test]
        public void SortColorNames_trims_lowercases_and_filters_unknown()
        {
            var result = LedgeCardHtmlBaker.SortColorNames(new[] { " Rha ", "UNKNOWN", "WIM", "" });
            CollectionAssert.AreEqual(new[] { "rha", "wim" }, result);
        }

        [Test]
        public void SortColorNames_null_returns_empty()
        {
            Assert.AreEqual(0, LedgeCardHtmlBaker.SortColorNames(null).Count);
        }

        // ---------- SelectGradientColors ----------

        [Test]
        public void SelectGradientColors_passes_through_when_wry_absent()
        {
            var input = new[] { "rha", "vei" };
            CollectionAssert.AreEqual(input, LedgeCardHtmlBaker.SelectGradientColors(input));
        }

        [Test]
        public void SelectGradientColors_with_wry_expands_to_twelve_chromatic()
        {
            var result = LedgeCardHtmlBaker.SelectGradientColors(new[] { "wry" });
            Assert.AreEqual(12, result.Count);
            CollectionAssert.DoesNotContain(result, "wry");
            CollectionAssert.DoesNotContain(result, "ohm");
            Assert.AreEqual("rha", result[0]);
            Assert.AreEqual("sace", result[11]);
        }

        [Test]
        public void SelectGradientColors_empty_returns_empty()
        {
            Assert.AreEqual(0, LedgeCardHtmlBaker.SelectGradientColors(new string[0]).Count);
        }

        // ---------- BuildMainGradientCss ----------

        [Test]
        public void BuildMainGradientCss_single_color_uses_darker_variant()
        {
            var css = LedgeCardHtmlBaker.BuildMainGradientCss(new[] { "rha" });
            Assert.AreEqual("linear-gradient(135deg,rgb(192,64,64),rgb(160,32,32))", css);
        }

        [Test]
        public void BuildMainGradientCss_multi_color_spreads_stops_evenly()
        {
            var css = LedgeCardHtmlBaker.BuildMainGradientCss(new[] { "rha", "yun" });
            Assert.AreEqual("linear-gradient(135deg,rgb(192,64,64) 0%,rgb(64,192,64) 100%)", css);
        }

        [Test]
        public void BuildMainGradientCss_three_color_midstop_at_fifty()
        {
            var css = LedgeCardHtmlBaker.BuildMainGradientCss(new[] { "rha", "quae", "yun" });
            StringAssert.Contains("rgb(64,64,192) 50%", css);
        }

        // ---------- BuildBorderColorCss ----------

        [Test]
        public void BuildBorderColorCss_is_seventy_percent_of_average()
        {
            var css = LedgeCardHtmlBaker.BuildBorderColorCss(new[] { "rha" });
            // rha = (192, 64, 64), 0.7x = (134.4, 44.8, 44.8) → (134, 45, 45)
            Assert.AreEqual("rgb(134,45,45)", css);
        }

        [Test]
        public void BuildBorderColorCss_averages_multi_then_scales()
        {
            // rha (192,64,64) + yun (64,192,64) = avg (128,128,64); 0.7x = (89.6, 89.6, 44.8) → (90, 90, 45)
            var css = LedgeCardHtmlBaker.BuildBorderColorCss(new[] { "rha", "yun" });
            Assert.AreEqual("rgb(90,90,45)", css);
        }

        // ---------- BuildTextBgCss ----------

        [Test]
        public void BuildTextBgCss_single_color_is_rgba_tint()
        {
            Assert.AreEqual("rgba(192,64,64,0.24)",
                LedgeCardHtmlBaker.BuildTextBgCss(new[] { "rha" }));
        }

        [Test]
        public void BuildTextBgCss_multi_color_builds_gradient_with_alpha_stops()
        {
            var css = LedgeCardHtmlBaker.BuildTextBgCss(new[] { "rha", "yun" });
            Assert.AreEqual(
                "linear-gradient(135deg,rgba(192,64,64,0.24) 0%,rgba(64,192,64,0.24) 100%)", css);
        }

        // ---------- ComputeMidpointRgb ----------

        [Test]
        public void ComputeMidpointRgb_single_returns_itself()
        {
            var mid = LedgeCardHtmlBaker.ComputeMidpointRgb(new[] { "wim" });
            Assert.AreEqual((192, 64, 192), mid);
        }

        [Test]
        public void ComputeMidpointRgb_two_interpolates_at_half()
        {
            // rha (192,64,64) ↔ yun (64,192,64) at t=0.5 → (128,128,64)
            var mid = LedgeCardHtmlBaker.ComputeMidpointRgb(new[] { "rha", "yun" });
            Assert.AreEqual((128, 128, 64), mid);
        }

        [Test]
        public void ComputeMidpointRgb_odd_count_returns_center()
        {
            var mid = LedgeCardHtmlBaker.ComputeMidpointRgb(new[] { "rha", "quae", "yun" });
            // quae = (64, 64, 192)
            Assert.AreEqual((64, 64, 192), mid);
        }

        [Test]
        public void ComputeMidpointRgb_empty_returns_black()
        {
            Assert.AreEqual((0, 0, 0), LedgeCardHtmlBaker.ComputeMidpointRgb(new string[0]));
        }

        // ---------- BuildFlavorOverlayCss ----------

        [Test]
        public void BuildFlavorOverlayCss_wraps_midpoint_in_four_stop_gradient()
        {
            var css = LedgeCardHtmlBaker.BuildFlavorOverlayCss(new[] { "wim" });
            Assert.AreEqual(
                "linear-gradient(to bottom, transparent 0%, rgb(192,64,192) 25%, rgb(192,64,192) 75%, transparent 100%)",
                css);
        }

        // ---------- ValidateColorCombo ----------

        [Test]
        public void ValidateColorCombo_valid_returns_empty()
        {
            Assert.AreEqual("", LedgeCardHtmlBaker.ValidateColorCombo(new[] { "rha" }));
            Assert.AreEqual("", LedgeCardHtmlBaker.ValidateColorCombo(new[] { "rha", "yun" }));
            Assert.AreEqual("", LedgeCardHtmlBaker.ValidateColorCombo(new[] { "ohm" }));
            Assert.AreEqual("", LedgeCardHtmlBaker.ValidateColorCombo(new[] { "ohm", "rha" }));
        }

        [Test]
        public void ValidateColorCombo_more_than_four_chromatic_warns()
        {
            var combo = new[] { "rha", "dau", "wim", "pfi", "quae" };
            Assert.AreEqual("More than 4 chromatic colors selected",
                LedgeCardHtmlBaker.ValidateColorCombo(combo));
        }

        [Test]
        public void ValidateColorCombo_ohm_with_multiple_chromatic_warns()
        {
            var combo = new[] { "ohm", "rha", "yun" };
            Assert.AreEqual("Ohm should only pair with a single color",
                LedgeCardHtmlBaker.ValidateColorCombo(combo));
        }

        [Test]
        public void ValidateColorCombo_wry_alone_or_with_chromatic_is_valid()
        {
            Assert.AreEqual("", LedgeCardHtmlBaker.ValidateColorCombo(new[] { "wry" }));
            Assert.AreEqual("",
                LedgeCardHtmlBaker.ValidateColorCombo(new[] { "wry", "rha", "dau", "wim", "pfi", "quae" }));
        }

        [Test]
        public void ValidateColorCombo_ohm_plus_wry_overrides_other_messages()
        {
            var combo = new[] { "ohm", "wry", "rha", "dau", "wim", "pfi", "quae" };
            Assert.AreEqual("Ohm and Wry should not be combined",
                LedgeCardHtmlBaker.ValidateColorCombo(combo));
        }

        [Test]
        public void ValidateColorCombo_empty_returns_empty()
        {
            Assert.AreEqual("", LedgeCardHtmlBaker.ValidateColorCombo(new string[0]));
            Assert.AreEqual("", LedgeCardHtmlBaker.ValidateColorCombo(null));
        }
    }
}
