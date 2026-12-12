using System;
using Game.App;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Unity
{
    internal sealed class PhotoHud
    {
        private static readonly string[] Names = { "Rust Fox", "Moss Hare", "Crest Finch", "River Turtle", "Amber Deer" };
        private readonly Func<bool> acceptInput;
        private readonly PhotoImages images;
        private readonly Action start;
        private readonly Action exit;
        private readonly Action<int, int?> select;
        private readonly Action submit;
        private readonly VisualElement course;
        private readonly VisualElement menu;
        private readonly Label time;
        private readonly Label exposure;
        private readonly Label message;
        private PhotoScreen? drawn;
        private int species;

        public PhotoHud(VisualElement root, PhotoImages images, Func<bool> acceptInput, Action start, Action exit,
            Action<int, int?> select, Action submit)
        {
            this.acceptInput = acceptInput;
            root.RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            this.images = images;
            this.start = start;
            this.exit = exit;
            this.select = select;
            this.submit = submit;
            course = root.Q("course");
            menu = root.Q("menu");
            time = root.Q<Label>("time");
            exposure = root.Q<Label>("exposure");
            message = root.Q<Label>("message");
        }

        public static string NameOf(int id) => Names[id];

        public void RefreshSelection(PhotoAlbum album)
        {
            var selected = album.Selected(species);
            menu.Q<Label>("selection-details").text = Details(selected);
            menu.Q<Button>("leave-blank").SetEnabled(selected != null);
            menu.Q<Button>("submit-album").text = $"Submit album   /   {album.Total} pts";
            menu.Query<Button>(className: "photo").ForEach(button =>
                button.EnableInClassList("selected", button.userData == selected));
        }

        public void Draw(PhotoFlow flow, int seconds, int zoom, string feedback)
        {
            if (flow.Screen == PhotoScreen.Course)
            {
                time.text = $"{seconds - flow.Tick / PhotoFlow.TickRate:00}s remaining";
                exposure.text = $"{PhotoAlbum.Capacity - flow.Album.Exposures:00} exposures  /  Zoom {zoom + 1}";
                message.text = feedback;
            }

            if (drawn == flow.Screen)
            {
                return;
            }

            drawn = flow.Screen;
            var shooting = flow.Screen == PhotoScreen.Course;
            course.style.display = shooting ? DisplayStyle.Flex : DisplayStyle.None;
            menu.style.display = shooting ? DisplayStyle.None : DisplayStyle.Flex;
            menu.Clear();
            switch (flow.Screen)
            {
                case PhotoScreen.Title:
                    species = 0;
                    Menu("Alder Reserve", "Photograph five species on a moving field survey.");
                    menu.Add(Label("Mouse: aim   •   Wheel: zoom   •   Click / Space: shutter   •   Esc: pause", "copy"));
                    menu.Add(Button("Begin survey", start));
                    break;
                case PhotoScreen.Paused:
                    Menu("Survey paused", "Your place on the trail is held.");
                    menu.Add(Button("Resume", start));
                    menu.Add(Button("Return to title", exit));
                    break;
                case PhotoScreen.Selection:
                    Selection(flow);
                    break;
                case PhotoScreen.Result:
                    Menu("Survey results", $"{flow.Album.Total} / 500 points");
                    for (var id = 0; id < Names.Length; id++)
                    {
                        var photo = flow.Album.Selected(id);
                        menu.Add(Label($"{Names[id]}   •   {Details(photo)}", "result"));
                    }

                    menu.Add(Button("Survey again", start));
                    break;
            }
        }

        private void Selection(PhotoFlow flow)
        {
            Menu("Field album", "Choose one photograph per species.");
            var tabs = new VisualElement();
            tabs.AddToClassList("tabs");
            menu.Add(tabs);
            for (var id = 0; id < Names.Length; id++)
            {
                var target = id;
                var tab = Button(Names[id], () =>
                {
                    species = target;
                    drawn = null;
                    Draw(flow, 0, 0, string.Empty);
                });
                tab.name = $"species-{id}";
                tab.EnableInClassList("selected", species == id);
                tabs.Add(tab);
            }

            var details = Label(string.Empty, "result");
            details.name = "selection-details";
            menu.Add(details);
            var scroll = new ScrollView(ScrollViewMode.Horizontal)
            {
                verticalScrollerVisibility = ScrollerVisibility.Hidden
            };
            scroll.AddToClassList("contact");
            scroll.horizontalScroller.AddToClassList("contact-scrollbar");
            scroll.contentContainer.style.flexDirection = FlexDirection.Row;
            foreach (var photo in flow.Album.Photos)
            {
                if (photo.Species != species)
                {
                    continue;
                }

                var chip = Button(string.Empty, () => select(species, photo.Id));
                chip.name = $"photo-{photo.Id}";
                chip.AddToClassList("photo");
                chip.userData = photo;
                var image = new Image { image = images[photo.Id], scaleMode = UnityEngine.ScaleMode.ScaleToFit };
                image.AddToClassList("thumb");
                chip.Add(image);
                chip.Add(Label($"#{photo.Id + 1:00}   /   {photo.Score.Total} pts", "caption"));
                scroll.Add(chip);
            }

            menu.Add(scroll);
            var actions = new VisualElement();
            actions.AddToClassList("tabs");
            var skip = Button("Leave blank", () => select(species, null));
            skip.name = "leave-blank";
            actions.Add(skip);
            var finish = Button(string.Empty, submit);
            finish.name = "submit-album";
            actions.Add(finish);
            menu.Add(actions);
            RefreshSelection(flow.Album);
        }

        private static string Details(Photo photo)
        {
            if (photo == null)
            {
                return "No submission   /   0 pts";
            }

            var score = photo.Score;
            return $"{score.Total:00} pts   /   Frame {score.Composition}   Distance {score.Distance}   Facing {score.Facing}   Pose {score.Pose}";
        }

        private void Menu(string title, string subtitle)
        {
            menu.Add(Label(title, "headline"));
            menu.Add(Label(subtitle, "copy"));
        }

        private static Label Label(string content, string style)
        {
            var label = new Label(content);
            label.AddToClassList(style);
            return label;
        }

        private void OnPointerDown(PointerDownEvent evt)
        {
            if (!acceptInput())
            {
                evt.StopImmediatePropagation();
            }
        }

        private Button Button(string title, Action action)
        {
            var button = new Button(() =>
            {
                if (acceptInput())
                {
                    action();
                }
            })
            {
                text = title
            };
            button.AddToClassList("action");
            return button;
        }
    }
}
