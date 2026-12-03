using System.Reflection;

var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0";
Console.WriteLine($"BoltFetch {version}");
