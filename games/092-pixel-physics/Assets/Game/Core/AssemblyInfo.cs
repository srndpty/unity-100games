using System.Runtime.CompilerServices;

// 生成時の書き込み（SandWorld.SetGenerated）は Core の中だけが使う。テストにだけ公開する
// （Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G092.Core.Tests")]
