using PatientFlow.Core;

namespace PatientFlow.Tests;

public class NisXmlParserTests
{
    [Fact]
    public void Parses_windows1250_with_diacritics()
    {
        var m = NisXmlParser.Parse(Samples.Xml("112", "1", "Ambulancia č. 1"));
        Assert.Equal(new NisMessage("112", "1", "Ambulancia č. 1"), m);
    }

    [Fact]
    public void Parses_windows1250_without_declaration()
    {
        var bytes = Encodings.Windows1250.GetBytes("<CEKARNA><CISLOPACIENTA>7</CISLOPACIENTA><DVEREID>2</DVEREID><DVERE>Röntgen ľavé krídlo</DVERE></CEKARNA>");
        Assert.Equal("Röntgen ľavé krídlo", NisXmlParser.Parse(bytes).DoorLabel);
    }

    [Fact]
    public void Parses_utf8_with_bom()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes("<CEKARNA><CISLOPACIENTA>5</CISLOPACIENTA><DVEREID>3</DVEREID><DVERE>Čakáreň</DVERE></CEKARNA>")).ToArray();
        var m = NisXmlParser.Parse(bytes);
        Assert.Equal(("5", "3", "Čakáreň"), (m.PatientNo, m.DoorId, m.DoorLabel));
    }

    [Fact]
    public void Falls_back_to_CISLODVERI_and_default_door()
    {
        var m = NisXmlParser.Parse(System.Text.Encoding.ASCII.GetBytes("<CEKARNA><CISLOPACIENTA>9</CISLOPACIENTA><CISLODVERI>4</CISLODVERI></CEKARNA>"));
        Assert.Equal("4", m.DoorId);
        Assert.Null(m.DoorLabel);
        Assert.Equal("1", NisXmlParser.Parse(System.Text.Encoding.ASCII.GetBytes("<CEKARNA><CISLOPACIENTA>9</CISLOPACIENTA></CEKARNA>")).DoorId);
    }

    [Theory]
    [InlineData("<CEKARNA><DVEREID>1</DVEREID></CEKARNA>")]
    [InlineData("<INE><CISLOPACIENTA>1</CISLOPACIENTA></INE>")]
    [InlineData("<CEKARNA><CISLOPACIENTA>1</CISLOPACIENTA>")]
    [InlineData("")]
    public void Rejects_invalid(string xml)
    {
        Assert.Throws<FormatException>(() => NisXmlParser.Parse(System.Text.Encoding.ASCII.GetBytes(xml)));
    }

    [Fact]
    public void Reads_all_sample_files()
    {
        var files = Directory.GetFiles(Path.Combine(Samples.Dir, "pacienti"), "*.xml");
        Assert.Equal(4, files.Length);
        var msgs = files.Order().Select(NisXmlParser.ParseFile).ToList();
        Assert.Equal(["101", "102", "103", "104"], msgs.Select(m => m.PatientNo));
        Assert.Equal("Ambulancia č. 2", msgs[2].DoorLabel);
    }

    [Fact]
    public void Write_roundtrips()
    {
        var m = new NisMessage("33", "2", "Sono & RTG");
        Assert.Equal(m, NisXmlParser.Parse(NisXmlParser.Write(m)));
    }
}
