using System.Runtime.CompilerServices;

// 出目や位置を手で決めるテストのため、Core・App のテストと PlayMode のテストにだけ internal を公開する（Unity と dotnet でアセンブリ名が違う）。
[assembly: InternalsVisibleTo("Game.Core.Tests")]
[assembly: InternalsVisibleTo("G076.Core.Tests")]
[assembly: InternalsVisibleTo("Game.App.Tests")]
[assembly: InternalsVisibleTo("G076.App.Tests")]
[assembly: InternalsVisibleTo("Game.Unity.Tests")]
