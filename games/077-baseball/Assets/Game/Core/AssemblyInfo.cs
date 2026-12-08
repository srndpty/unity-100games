using System.Runtime.CompilerServices;

// 場面を置く・結果を直接当てるテストのため、Core・App のテストと PlayMode のテストにだけ internal を公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G077.Core.Tests")]
[assembly: InternalsVisibleTo("Game.App.Tests")]
[assembly: InternalsVisibleTo("G077.App.Tests")]
[assembly: InternalsVisibleTo("Game.Unity.Tests")]
