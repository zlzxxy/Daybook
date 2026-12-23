internal static partial class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Pass a scratch directory for offline tests.");
            RunOffline(args[0]);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
