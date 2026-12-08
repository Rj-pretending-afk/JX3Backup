using System.Text;

namespace JX3ConfigSwitcher.Services;

internal static class ChineseTextEncoding
{
    private static readonly Encoding GbEncoding = CreateEncoding();

    public static Encoding Gbk => GbEncoding;

    public static string Decode(byte[] bytes) => GbEncoding.GetString(bytes);

    public static byte[] Encode(string text) => GbEncoding.GetBytes(text);

    private static Encoding CreateEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(936);
    }
}
