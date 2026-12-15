using System.Runtime.CompilerServices;

// 生成時の書き込み（VoxelWorld.SetGenerated）は Core の中だけが使う。測定のためにテストにだけ公開する
// （Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G091.Core.Tests")]
