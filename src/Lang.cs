namespace PrismLink;

internal static class Lang
{
    public static bool English { get; set; }
    public static string Text(string zh, string en) => English ? en : zh;
}
