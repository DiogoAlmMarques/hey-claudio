using System.IO;
using System.Speech.Recognition;
using System.Text;

// The wake phrase, with Portuguese pronunciations of "Claudio" written as phonemes.
static partial class HeyClaudio
{
    static readonly string[] HeySounds = { "H EI", "EI", "E", "H E", "O" };
    static readonly string[] ClaudioSounds = { "K L AU D I U", "K L AU D J U", "K L AU DH J U", "K L AU DH I U", "K L AU D J AX", "K L AU D I AX", "K L AU D J" };

    static Grammar WakeGrammar(bool withHey)
    {
        var x = new StringBuilder("<grammar version=\"1.0\" xml:lang=\"en-US\" root=\"r\" xmlns=\"http://www.w3.org/2001/06/grammar\" " +
            "xmlns:sapi=\"http://schemas.microsoft.com/Speech/2002/06/SRGSExtensions\" sapi:alphabet=\"x-microsoft-ups\"><rule id=\"r\" scope=\"public\"><one-of>"); if (withHey) {
        foreach (string h in HeySounds) x.Append("<item><token sapi:pron=\"" + h + "\">hey</token></item>");
        x.Append("</one-of><one-of>"); } x.Append("<item>claudio</item>"); if (withHey) x.Append("<item>claude</item><item>claudia</item><item>cloud</item><item>cloudy</item>");
        foreach (string c in ClaudioSounds) x.Append("<item><token sapi:pron=\"" + c + "\">claudio</token></item>");
        x.Append("</one-of></rule></grammar>");
        return new Grammar(new MemoryStream(Encoding.UTF8.GetBytes(x.ToString()))) { Name = withHey ? "wake" : "name" };
    }

    // "Volta para o Claudio" / "volta para o assistente": back to the main chat from any other one.
    static Grammar BackGrammar()
    {
        var x = new StringBuilder("<grammar version=\"1.0\" xml:lang=\"en-US\" root=\"r\" xmlns=\"http://www.w3.org/2001/06/grammar\" " +
            "xmlns:sapi=\"http://schemas.microsoft.com/Speech/2002/06/SRGSExtensions\" sapi:alphabet=\"x-microsoft-ups\"><rule id=\"r\" scope=\"public\"><one-of><item>back to</item><item>go back to</item><item>get back to</item><item>take me back to</item><item>bring me back to</item><item>take me to</item><item>return to</item><item>switch to</item><item>switch back to</item>");
        foreach (string v in new[] { "V O L T AX", "V AO L T AX" })
            foreach (string p in new[] { "P AX R AX U", "P AX R U", "P R O", "AU" })
                x.Append("<item><token sapi:pron=\"" + v + "\">volta</token> <token sapi:pron=\"" + p + "\">para</token></item>");
        x.Append("</one-of><one-of><item>claudio</item><item>claude</item><item>claudia</item><item>cloud</item><item>the assistant</item><item>my assistant</item><item>assistant</item><item>the main chat</item>");
        foreach (string c in ClaudioSounds) x.Append("<item><token sapi:pron=\"" + c + "\">claudio</token></item>");
        foreach (string s in new[] { "AX S I SH T EH N T", "AX S I S T EH N T", "AX S I SH T EH N T I" }) x.Append("<item><token sapi:pron=\"" + s + "\">assistente</token></item>");
        x.Append("</one-of></rule></grammar>");
        return new Grammar(new MemoryStream(Encoding.UTF8.GetBytes(x.ToString()))) { Name = "wake" };
    }
}
