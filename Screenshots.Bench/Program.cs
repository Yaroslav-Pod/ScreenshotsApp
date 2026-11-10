// Entry point of the evaluation console.
using Screenshots.Bench;

if (args.Length > 0 && args[0] == "ocr")
{
    return await OcrCommand.RunAsync(args[1..]);
}

Console.WriteLine("Usage: Screenshots.Bench ocr --models <folder> [--out <file>] [--print] <image-or-folder>...");
Console.WriteLine("       Screenshots.Bench search (not implemented yet)");
return args.Length == 0 ? 0 : 64;
