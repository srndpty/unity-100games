using System.Runtime.CompilerServices;

// 列車を手で置くテストのため、Core・App のテストと PlayMode のテストにだけ internal を公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G075.Core.Tests")]
[assembly: InternalsVisibleTo("Game.App.Tests")]
[assembly: InternalsVisibleTo("G075.App.Tests")]
[assembly: InternalsVisibleTo("Game.Unity.Tests")]
