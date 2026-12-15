using System.Runtime.CompilerServices;

// 自機の 1 Tick（Player.Step）と姿勢の補正の内部は GravityRun だけが呼ぶ。測定のためにテストにだけ公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G090.Core.Tests")]
