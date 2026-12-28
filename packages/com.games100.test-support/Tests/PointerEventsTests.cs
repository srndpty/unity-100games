using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Unity.Tests;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Games100.TestSupport.Tests
{
    public sealed class PointerEventsTests
    {
        private GameObject _host;
        private PanelSettings _settings;
        private VisualTreeAsset _tree;
        private Button _button;
        private int _clicks;
        private PointerTrace _first;
        private PointerTrace _second;

        [UnitySetUp]
        public IEnumerator Connect()
        {
            _clicks = 0;
            _button = new Button(() => _clicks++) { text = "選択" };
            _button.style.width = 160;
            _button.style.height = 60;
            _host = new GameObject("Test panel");
            _host.SetActive(false);
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _tree = ScriptableObject.CreateInstance<VisualTreeAsset>();
            var panel = _host.AddComponent<PanelRenderer>();
            panel.panelSettings = _settings;
            panel.visualTreeAsset = _tree;
            panel.RegisterUIReloadCallback((PanelRenderer renderer, VisualElement root, int version) => root.Add(_button));
            _host.SetActive(true);
            yield return null;
            yield return null;
            Assert.That(_button.panel, Is.Not.Null);
        }

        [UnityTearDown]
        public IEnumerator Disconnect()
        {
            // 中断時に Up を補うとクリックになる。要素ごと切り離す。
            _first?.Dispose();
            _second?.Dispose();
            _button?.RemoveFromHierarchy();
            Object.Destroy(_host);
            Object.Destroy(_tree);
            Object.Destroy(_settings);
            yield return null;
        }

        [UnityTest]
        public IEnumerator LeftButtonAtCenter([Values(0, 3)] int frames)
        {
            var events = new List<(string, int, Vector2)>();
            _button.RegisterCallback<PointerDownEvent>(e => events.Add(("down", e.button, e.position)), TrickleDown.TrickleDown);
            _button.RegisterCallback<PointerUpEvent>(e => events.Add(("up", e.button, e.position)), TrickleDown.TrickleDown);
            var center = _button.worldBound.center;
            PointerEvents.Down(_button);
            Assert.That(_clicks, Is.Zero);
            Assert.That(events.Count, Is.EqualTo(1));
            for (var i = 0; i < frames; i++) { yield return null; }
            _button.text = "更新";
            PointerEvents.Up(_button);
            Assert.That(events, Is.EqualTo(new[] { ("down", 0, center), ("up", 0, _button.worldBound.center) }));
            Assert.That(_clicks, Is.EqualTo(1));
            PointerEvents.Click(_button);
            Assert.That(_clicks, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator DetachedPressDoesNotClick()
        {
            var parent = _button.parent;
            PointerEvents.Down(_button);
            _button.RemoveFromHierarchy();
            Assert.Throws<InvalidOperationException>(() => PointerEvents.Up(_button));
            Assert.Throws<InvalidOperationException>(() => PointerEvents.Down(new Button()));
            Assert.That(_clicks, Is.Zero);
            var next = new Button(() => _clicks++);
            next.style.width = 100;
            next.style.height = 40;
            parent.Add(next);
            yield return null;
            PointerEvents.Click(next);
            Assert.That(_clicks, Is.EqualTo(1));
        }

        [Test]
        public void ExplicitTargetAndPosition()
        {
            var point = _button.worldBound.center + Vector2.left;
            var end = _button.worldBound.center + Vector2.right;
            var parent = _button.parent;
            var targets = new List<object>();
            parent.RegisterCallback<PointerDownEvent>(e => targets.Add(e.target), TrickleDown.TrickleDown);
            // 捕捉中の Up は親を通らないことがある。
            _button.RegisterCallback<PointerUpEvent>(e => targets.Add(e.target), TrickleDown.TrickleDown);
            var seen = new List<string>();
            _button.RegisterCallback<PointerDownEvent>(e => seen.Add(e.position == (Vector3)point ? "down" : "wrong"), TrickleDown.TrickleDown);
            _button.RegisterCallback<PointerUpEvent>(e => seen.Add(e.position == (Vector3)end ? "up" : "wrong"), TrickleDown.TrickleDown);
            _button.RegisterCallback<PointerCancelEvent>(_ => seen.Add("cancel"), TrickleDown.TrickleDown);
            _button.RegisterCallback<NavigationSubmitEvent>(_ => seen.Add("submit"), TrickleDown.TrickleDown);
            PointerEvents.Down(_button, point);
            PointerEvents.Up(_button, end);
            Assert.That(targets, Is.EqualTo(new[] { _button, _button }));
            PointerEvents.Cancel(_button);
            PointerEvents.Submit(_button);
            Assert.That(seen, Is.EqualTo(new[] { "down", "up", "cancel", "submit" }));
            var lost = false;
            _button.RegisterCallback<PointerCaptureOutEvent>(e =>
                lost = e.relatedTarget == parent && e.pointerId == PointerId.mousePointerId);
            PointerEvents.CaptureOut(_button, _button.parent);
            Assert.That(lost, Is.True);
        }

        [UnityTest]
        public IEnumerator ObserversFollowOnlyTheirButton()
        {
            var parent = _button.parent;
            var other = new Button { text = "別の選択" };
            parent.Add(other);
            yield return null;
            PointerEvents.Click(_button);
            using var first = _first = new PointerTrace(_button);
            using var second = _second = new PointerTrace(other);
            Assert.That(first.Events, Is.Empty);
            PointerEvents.Click(_button);
            Assert.That(first.Events.Where(k => k != PointerTrace.Kind.CaptureOut), Is.EqualTo(new[]
            {
                PointerTrace.Kind.Down, PointerTrace.Kind.Up, PointerTrace.Kind.Click,
            }));
            Assert.That(first.Downs, Is.EqualTo(1));
            Assert.That(first.Ups, Is.EqualTo(1));
            Assert.That(first.Clicks, Is.EqualTo(1));
            Assert.That(second.Events, Is.Empty);
            PointerEvents.Cancel(_button);
            PointerEvents.CaptureOut(other, _button);
            Assert.That(first.Count(PointerTrace.Kind.Cancel), Is.EqualTo(1));
            Assert.That(second.Count(PointerTrace.Kind.CaptureOut), Is.GreaterThanOrEqualTo(1));
            _button.RemoveFromHierarchy();
            first.Dispose();
            first.Dispose();
            var count = first.Events.Count;
            parent.Insert(0, _button);
            yield return null;
            PointerEvents.Click(_button);
            PointerEvents.Cancel(_button);
            PointerEvents.CaptureOut(_button, other);
            Assert.That(first.Events.Count, Is.EqualTo(count));
            PointerEvents.Click(other);
            Assert.That(second.Clicks, Is.EqualTo(1));
        }
    }
}
