using System.Runtime.CompilerServices;

// 試合の中身（敵の位置・状態・扉の本当の状態）は internal にして、画面と操縦役には PlayerView だけを渡す。
// テストからは場面を直接作るため、Core・App のテストと PlayMode のテストにだけ公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G073.Core.Tests")]
[assembly: InternalsVisibleTo("Game.App.Tests")]
[assembly: InternalsVisibleTo("G073.App.Tests")]
[assembly: InternalsVisibleTo("Game.Unity.Tests")]
