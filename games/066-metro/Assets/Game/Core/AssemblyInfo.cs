using System.Runtime.CompilerServices;

// テストから場面を直接作るため、内部の口を Core・App のテストと PlayMode のテストにだけ公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G066.Core.Tests")]
[assembly: InternalsVisibleTo("Game.App.Tests")]
[assembly: InternalsVisibleTo("G066.App.Tests")]
[assembly: InternalsVisibleTo("Game.Unity.Tests")]
