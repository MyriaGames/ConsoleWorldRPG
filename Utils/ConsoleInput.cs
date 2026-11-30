namespace Myria.ConsoleApp.Utils
{
    /// <summary>
    /// Every prompt reads through here. Console.ReadLine returns null once input has ended (closed
    /// pipe, Ctrl+Z / Ctrl+D), and the menus treated that as "invalid choice" and asked again -
    /// forever, at full speed. On end of input the Console now says goodbye and exits; an online
    /// session is saved by the realm when the connection drops.
    /// </summary>
    public static class ConsoleInput
    {
        public static string ReadLine()
        {
            string? line = Console.ReadLine();
            if (line != null) return line;

            Console.WriteLine();
            Console.WriteLine(Localization.T("app.goodbye"));
            Environment.Exit(0);
            return ""; // unreachable
        }
    }
}
