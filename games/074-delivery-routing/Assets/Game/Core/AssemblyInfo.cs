using System.Runtime.CompilerServices;

// 盤を手で組むテストのため、Core・App のテストと PlayMode のテストにだけ internal を公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G074.Core.Tests")]
[assembly: InternalsVisibleTo("Game.App.Tests")]
[assembly: InternalsVisibleTo("G074.App.Tests")]
[assembly: InternalsVisibleTo("Game.Unity.Tests")]
