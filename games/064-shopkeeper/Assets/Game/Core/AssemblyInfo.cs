using System.Runtime.CompilerServices;

// テストから場面（取り置き・再生）を直接作るため、内部の口を Core・App のテストと PlayMode のテストにだけ公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G064.Core.Tests")]
[assembly: InternalsVisibleTo("Game.App.Tests")]
[assembly: InternalsVisibleTo("G064.App.Tests")]
[assembly: InternalsVisibleTo("Game.Unity.Tests")]
