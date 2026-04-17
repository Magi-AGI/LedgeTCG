using System;
using Magi.LedgeTCG.UI;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class HtmlSubsetParserTests
    {
        [Test]
        public void Parse_returns_single_element_with_tag_and_attrs()
        {
            var roots = HtmlSubsetParser.Parse("<div class=\"lg-card\">hi</div>");
            Assert.AreEqual(1, roots.Count);
            Assert.AreEqual(HtmlNodeKind.Element, roots[0].Kind);
            Assert.AreEqual("div", roots[0].Tag);
            Assert.IsTrue(roots[0].HasClass("lg-card"));
            Assert.AreEqual(1, roots[0].Children.Count);
            Assert.AreEqual(HtmlNodeKind.Text, roots[0].Children[0].Kind);
            Assert.AreEqual("hi", roots[0].Children[0].Text);
        }

        [Test]
        public void Parse_handles_nested_inline_markup()
        {
            var roots = HtmlSubsetParser.Parse(
                "<p><strong>Key</strong> &#8212; body <em>note</em></p>");
            var p = roots[0];
            Assert.AreEqual("p", p.Tag);
            Assert.AreEqual(3, p.Children.Count);
            Assert.AreEqual("strong", p.Children[0].Tag);
            Assert.AreEqual("Key", p.Children[0].Children[0].Text);
            Assert.AreEqual(" \u2014 body ", p.Children[1].Text);
            Assert.AreEqual("em", p.Children[2].Tag);
            Assert.AreEqual("note", p.Children[2].Children[0].Text);
        }

        [Test]
        public void Parse_treats_img_as_void_element()
        {
            var roots = HtmlSubsetParser.Parse("<div><img src=\"/a.png\" alt=\"x\"/></div>");
            var img = roots[0].Children[0];
            Assert.AreEqual("img", img.Tag);
            Assert.AreEqual(0, img.Children.Count);
            Assert.AreEqual("/a.png", img.GetAttr("src"));
            Assert.AreEqual("x", img.GetAttr("alt"));
        }

        [Test]
        public void Parse_consumes_style_raw_text_without_descending()
        {
            var roots = HtmlSubsetParser.Parse(
                "<style>.lg-card { color: red; } /* < not a tag */</style><div>x</div>");
            Assert.AreEqual(2, roots.Count);
            Assert.AreEqual("style", roots[0].Tag);
            Assert.AreEqual(1, roots[0].Children.Count);
            StringAssert.Contains("color: red", roots[0].Children[0].Text);
            Assert.AreEqual("div", roots[1].Tag);
        }

        [Test]
        public void Parse_decodes_quoted_entities_in_attributes()
        {
            var roots = HtmlSubsetParser.Parse(
                "<a href=\"/Color+Dau\" data-slot=\"{&quot;k&quot;:&quot;v&quot;}\">DAU</a>");
            var a = roots[0];
            Assert.AreEqual("/Color+Dau", a.GetAttr("href"));
            Assert.AreEqual("{\"k\":\"v\"}", a.GetAttr("data-slot"));
        }

        [Test]
        public void Parse_rejects_unsupported_tag()
        {
            Assert.Throws<InvalidOperationException>(
                () => HtmlSubsetParser.Parse("<table><tr><td>x</td></tr></table>"));
        }

        [Test]
        public void Parse_rejects_unterminated_element()
        {
            Assert.Throws<InvalidOperationException>(
                () => HtmlSubsetParser.Parse("<div><span>oops"));
        }

        [Test]
        public void Parse_rejects_unterminated_attribute_quote()
        {
            Assert.Throws<InvalidOperationException>(
                () => HtmlSubsetParser.Parse("<div class=\"broken>x</div>"));
        }

        [Test]
        public void Parse_skips_html_comments()
        {
            var roots = HtmlSubsetParser.Parse("<!-- c --><div>x</div>");
            Assert.AreEqual(1, roots.Count);
            Assert.AreEqual("div", roots[0].Tag);
        }
    }
}
