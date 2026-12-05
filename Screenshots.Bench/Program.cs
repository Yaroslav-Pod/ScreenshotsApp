// Entry point of the evaluation console.
using Screenshots.Bench;

if (args.Length > 0 && args[0] == "ocr")
{
    return await OcrCommand.RunAsync(args[1..]);
}

if (args.Length > 0 && args[0] == "speed")
{
    return await SpeedCommand.RunAsync(args[1..]);
}

Console.WriteLine("Usage: Screenshots.Bench ocr --models <folder> [--out <file>] [--print] <image-or-folder>...");
Console.WriteLine("       Screenshots.Bench speed --db <copy of screenshots.db> [--queries <file>] [--out <file.md>] [--models <folder>] [--show-text]");
Console.WriteLine("       Screenshots.Bench search (not implemented yet)");
return args.Length == 0 ? 0 : 64;
