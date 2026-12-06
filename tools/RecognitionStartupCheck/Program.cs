using System.Reflection;
using System.IO;

if (args.Length != 1)
    throw new ArgumentException("Usage: RecognitionStartupCheck <published-directory>");

// Exercise the same startup path used by MainWindow, against files actually
// delivered to the user. Unit tests alone cannot catch missing publish assets.
AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", Path.GetFullPath(args[0]));
try
{
    var assembly = typeof(MabiLifeAssistant.MainWindow).Assembly;
    var type = assembly.GetType("MabiLifeAssistant.ScreenTextRecognizer", throwOnError: true)!;
    using var recognizer = (IDisposable)type.GetMethod("Create", Type.EmptyTypes)!.Invoke(null, null)!;
    Console.WriteLine("PASS: published OCR initializes; recognition startup requirement is satisfied.");
}
catch (TargetInvocationException exception)
{
    Console.Error.WriteLine($"FAIL: recognition unavailable; Start remains disabled. {exception.InnerException?.Message}");
    return 1;
}
return 0;
