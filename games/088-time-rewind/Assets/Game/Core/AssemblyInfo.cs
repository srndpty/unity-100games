using System.Runtime.CompilerServices;

// 自機を進める・運ぶ処理（Player.Step・Carry）は RewindRun の Tick だけが呼ぶ。測定のためにテストにだけ公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G088.Core.Tests")]
