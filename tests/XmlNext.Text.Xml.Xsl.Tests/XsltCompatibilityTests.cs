using Microsoft.VisualStudio.TestTools.UnitTesting;
using static XmlNext.Text.Xml.Xsl.Tests.XsltHelpers;

namespace XmlNext.Text.Xml.Xsl.Tests;

/// <summary>Stylesheets run by XmlNext.Text.Xml.Xsl and by XslCompiledTransform give the same result.</summary>
[TestClass]
public class XsltCompatibilityTests
{
    private const string Catalog = """
        <catalog xmlns:x="urn:extra">
          <!-- books -->
          <book id="b1" lang="en" year="1999"><title>Zebra Tales</title><price>12.50</price><author>Ann</author><author>Bob</author></book>
          <book id="b2" lang="fr" year="2005"><title>alpha</title><price>7</price><author>Cy</author></book>
          <book id="b3" lang="en" year="1999"><title>Alpha</title><price>30.125</price><author>Ann</author><x:note>signed</x:note></book>
          <magazine id="m1" year="2005"><title>Monthly</title><price>3</price></magazine>
          <?render fast?>
        </catalog>
        """;

    public static IEnumerable<object[]> Cases => new (string Name, string Xslt)[]
    {
        ("identity", """
            <xsl:template match="@*|node()"><xsl:copy><xsl:apply-templates select="@*|node()"/></xsl:copy></xsl:template>
            """),
        ("built-in rules and text", """
            <xsl:template match="title"><t><xsl:value-of select="."/></t></xsl:template>
            """),
        ("modes, priorities and conflicts", """
            <xsl:template match="/"><r><xsl:apply-templates select="catalog/*"/><xsl:apply-templates select="catalog/*" mode="short"/></r></xsl:template>
            <xsl:template match="*"><other name="{name()}"/></xsl:template>
            <xsl:template match="book"><book><xsl:value-of select="title"/></book></xsl:template>
            <xsl:template match="book[@lang='fr']" priority="2"><french><xsl:value-of select="title"/></french></xsl:template>
            <xsl:template match="catalog/book[price &gt; 20]"><expensive id="{@id}"/></xsl:template>
            <xsl:template match="*" mode="short"><s><xsl:value-of select="@id"/></s></xsl:template>
            """),
        ("for-each, sort and position", """
            <xsl:template match="/"><r>
              <xsl:for-each select="//book"><xsl:sort select="title" data-type="text" order="ascending"/><b pos="{position()}" of="{last()}"><xsl:value-of select="title"/></b></xsl:for-each>
              <xsl:for-each select="//price"><xsl:sort select="." data-type="number" order="descending"/><p><xsl:value-of select="."/></p></xsl:for-each>
              <xsl:for-each select="/catalog/*"><xsl:sort select="@year" data-type="number"/><xsl:sort select="@id" order="descending"/><i><xsl:value-of select="@id"/></i></xsl:for-each>
            </r></xsl:template>
            """),
        ("call-template, recursion and parameters", """
            <xsl:template match="/"><r>
              <xsl:call-template name="repeat"><xsl:with-param name="text" select="'ab'"/><xsl:with-param name="count" select="3"/></xsl:call-template>
              <xsl:call-template name="repeat"/>
              <xsl:apply-templates select="//book[1]"><xsl:with-param name="prefix">P-</xsl:with-param></xsl:apply-templates>
            </r></xsl:template>
            <xsl:template name="repeat"><xsl:param name="text" select="'x'"/><xsl:param name="count" select="1"/>
              <xsl:if test="$count &gt; 0"><xsl:value-of select="$text"/><xsl:call-template name="repeat"><xsl:with-param name="text" select="$text"/><xsl:with-param name="count" select="$count - 1"/></xsl:call-template></xsl:if>
            </xsl:template>
            <xsl:template match="book"><xsl:param name="prefix" select="'none'"/><b><xsl:value-of select="concat($prefix, @id)"/></b></xsl:template>
            """),
        ("variables and result tree fragments", """
            <xsl:variable name="total" select="sum(//price)"/>
            <xsl:variable name="label">Total: <b>bold</b></xsl:variable>
            <xsl:template match="/"><r total="{$total}" label="{$label}"><xsl:copy-of select="$label"/><xsl:value-of select="string-length($label)"/>
              <xsl:variable name="first" select="//book[1]"/><f><xsl:value-of select="$first/title"/></f></r></xsl:template>
            """),
        ("element, attribute, comment, processing-instruction and AVTs", """
            <xsl:template match="/"><xsl:element name="out" namespace="urn:out">
              <xsl:attribute name="count"><xsl:value-of select="count(//book)"/></xsl:attribute>
              <xsl:attribute name="x:flag" namespace="urn:flag">yes</xsl:attribute>
              <xsl:for-each select="//book"><xsl:element name="{concat('item-', @id)}"><xsl:attribute name="braces">{{<xsl:value-of select="@lang"/>}}</xsl:attribute></xsl:element></xsl:for-each>
              <lit a="{{literal}}" b="{@missing}x{1+1}"/>
              <xsl:comment> made by <xsl:value-of select="'xslt'"/> </xsl:comment>
              <xsl:processing-instruction name="pi">data <xsl:value-of select="2*3"/></xsl:processing-instruction>
            </xsl:element></xsl:template>
            """),
        ("choose, if and boolean logic", """
            <xsl:template match="book"><xsl:choose>
              <xsl:when test="price &lt; 10 and @lang = 'fr'"><cheap-fr/></xsl:when>
              <xsl:when test="not(price &lt; 20) or count(author) &gt; 1"><notable id="{@id}"/></xsl:when>
              <xsl:otherwise><plain/></xsl:otherwise></xsl:choose><xsl:if test="x:note" xmlns:x="urn:extra"><note/></xsl:if></xsl:template>
            <xsl:template match="text()"/>
            """),
        ("xsl:number", """
            <xsl:template match="/"><r><xsl:apply-templates select="//author|//book|//title"/>
              <n><xsl:number value="1234567" grouping-separator="," grouping-size="3"/></n>
              <n><xsl:number value="4" format="i"/>|<xsl:number value="28" format="A"/>|<xsl:number value="7" format="001"/>|<xsl:number value="3.5"/></n></r></xsl:template>
            <xsl:template match="book"><b><xsl:number format="a. "/><xsl:number level="any" count="book|magazine" format="[1]"/></b></xsl:template>
            <xsl:template match="author"><a><xsl:number level="multiple" count="book|author" format="1.1"/>-<xsl:number level="any" format="I"/></a></xsl:template>
            <xsl:template match="title"><t><xsl:number level="single" count="*" from="catalog" format="(1)"/></t></xsl:template>
            """),
        ("format-number and decimal formats", """
            <xsl:decimal-format name="eu" decimal-separator="," grouping-separator="."/>
            <xsl:template match="/"><r>
              <a><xsl:value-of select="format-number(1234567.891, '#,##0.00')"/></a>
              <b><xsl:value-of select="format-number(0.256, '0.0%')"/></b>
              <c><xsl:value-of select="format-number(-42.5, '#,##0.0;(#,##0.0)')"/></c>
              <d><xsl:value-of select="format-number(1234.5, '#.##0,00', 'eu')"/></d>
              <e><xsl:value-of select="format-number(7, '000')"/>|<xsl:value-of select="format-number(1 div 0, '#')"/>|<xsl:value-of select="format-number(number('x'), '#')"/></e>
              <f><xsl:value-of select="format-number(2.5, '#')"/>|<xsl:value-of select="format-number(0.125, '0.00')"/>|<xsl:value-of select="format-number(12, '$#,##0.00')"/></f>
            </r></xsl:template>
            """),
        ("keys and Muenchian grouping", """
            <xsl:key name="by-year" match="book|magazine" use="@year"/>
            <xsl:key name="by-author" match="book" use="author"/>
            <xsl:template match="/"><r>
              <xsl:for-each select="//*[@year][generate-id() = generate-id(key('by-year', @year)[1])]"><xsl:sort select="@year"/>
                <year value="{@year}" count="{count(key('by-year', @year))}"><xsl:for-each select="key('by-year', @year)"><i><xsl:value-of select="@id"/></i></xsl:for-each></year></xsl:for-each>
              <ann><xsl:value-of select="count(key('by-author', 'Ann'))"/></ann>
              <many><xsl:value-of select="count(key('by-author', //book/author))"/></many>
            </r></xsl:template>
            <xsl:template match="book[key('by-year', '2005')]"/>
            """),
        ("copy, attribute sets and copy-of", """
            <xsl:attribute-set name="base"><xsl:attribute name="kind">base</xsl:attribute><xsl:attribute name="v">1</xsl:attribute></xsl:attribute-set>
            <xsl:attribute-set name="more" use-attribute-sets="base"><xsl:attribute name="v">2</xsl:attribute></xsl:attribute-set>
            <xsl:template match="book"><xsl:copy use-attribute-sets="more"><xsl:copy-of select="@id|title"/></xsl:copy></xsl:template>
            <xsl:template match="magazine"><m xsl:use-attribute-sets="base" v="lit"/></xsl:template>
            <xsl:template match="/"><r><xsl:apply-templates select="//book|//magazine"/><xsl:copy-of select="//comment()|//processing-instruction()"/></r></xsl:template>
            """),
        ("namespaces: literal results, exclude-result-prefixes, aliases", """
            <xsl:namespace-alias stylesheet-prefix="axsl" result-prefix="xsl"/>
            <xsl:template match="/"><axsl:stylesheet version="1.0"><axsl:template match="{name(/*)}"><y:done xmlns:y="urn:y"/></axsl:template></axsl:stylesheet></xsl:template>
            """),
        ("whitespace stripping", """
            <xsl:strip-space elements="*"/><xsl:preserve-space elements="title"/>
            <xsl:template match="/"><r><xsl:value-of select="count(/catalog/node())"/>|<xsl:value-of select="count(//book[1]/node())"/></r></xsl:template>
            """),
        ("string and number functions", """
            <xsl:template match="/"><r>
              <a><xsl:value-of select="translate(normalize-space('  a  b   c '), 'abc', 'XY')"/></a>
              <b><xsl:value-of select="substring-before('2024-11-24', '-')"/>|<xsl:value-of select="substring-after('a=b', '=')"/>|<xsl:value-of select="substring('12345', 1.5, 2.6)"/></b>
              <c><xsl:value-of select="round(2.5)"/>|<xsl:value-of select="round(-2.5)"/>|<xsl:value-of select="floor(-1.5)"/>|<xsl:value-of select="ceiling(1.1)"/>|<xsl:value-of select="10 mod 3"/>|<xsl:value-of select="1 div 3"/></c>
              <d><xsl:value-of select="name(//x:note)" xmlns:x="urn:extra"/>|<xsl:value-of select="local-name(//*[local-name()='note'])"/>|<xsl:value-of select="namespace-uri(//*[local-name()='note'])"/></d>
              <e><xsl:value-of select="count(//book[lang('en')])"/>|<xsl:value-of select="boolean(//nothing)"/>|<xsl:value-of select="string(100)"/>|<xsl:value-of select="system-property('xsl:version')"/></e>
              <f><xsl:value-of select="function-available('key')"/>|<xsl:value-of select="function-available('nope')"/>|<xsl:value-of select="element-available('xsl:number')"/></f>
            </r></xsl:template>
            """),
        ("current() and predicates", """
            <xsl:template match="book"><b id="{@id}"><xsl:value-of select="count(//book[@year = current()/@year])"/></b></xsl:template>
            <xsl:template match="text()"/>
            """),
        ("apply-templates to attributes and text with built-ins", """
            <xsl:template match="/"><r><xsl:apply-templates select="//book/@*"/>|<xsl:apply-templates select="//title/text()"/></r></xsl:template>
            """),
        ("disable-output-escaping", """
            <xsl:template match="/"><r><xsl:text disable-output-escaping="yes">&lt;raw/&gt;</xsl:text><xsl:value-of select="'&lt;b&gt;x&lt;/b&gt;'" disable-output-escaping="yes"/><e><xsl:value-of select="'&lt;escaped&gt;'"/></e></r></xsl:template>
            """),
        ("xsl:text and stylesheet whitespace", """
            <xsl:template match="/"><r>
              <a>  <xsl:text>  kept  </xsl:text>  </a>
              <b xml:space="preserve">  <i/>  </b>
            </r></xsl:template>
            """),
        ("output to a fragment", """
            <xsl:template match="/"><xsl:for-each select="//book"><b><xsl:value-of select="@id"/></b>,</xsl:for-each></xsl:template>
            """),
    }.Select(c => new object[] { c.Name, c.Xslt });

    [TestMethod]
    [DynamicData(nameof(Cases))]
    public void SameAsXslCompiledTransform(string name, string body)
    {
        Compare(Stylesheet(body, " xmlns:x=\"urn:extra\" xmlns:axsl=\"urn:alias\" exclude-result-prefixes=\"x\""), Catalog, name);
    }
}
