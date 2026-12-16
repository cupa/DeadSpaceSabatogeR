using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.App.Debug
{
    /// <summary>
    /// Development tool: a panel of cheat buttons over the game (credits, nodes, health, ammo, items, levels).
    /// It only lays the buttons out; what they do is handed in by the game.
    /// </summary>
    public sealed class DebugPanel
    {
        private readonly VisualElement _body;
        private readonly Label _status;

        public VisualElement Root { get; }
        public bool IsOpen => Root.style.display == DisplayStyle.Flex;

        public DebugPanel(VisualElement parent)
        {
            Root = new VisualElement { name = "debug-panel" };
            var s = Root.style;
            s.position = Position.Absolute;
            s.right = 12;
            s.top = 12;
            s.width = 360;
            s.maxHeight = Length.Percent(94);
            s.paddingLeft = s.paddingRight = s.paddingTop = s.paddingBottom = 8;
            s.backgroundColor = new Color(0.03f, 0.08f, 0.1f, 0.92f);
            s.borderTopWidth = s.borderBottomWidth = s.borderLeftWidth = s.borderRightWidth = 1;
            s.borderTopColor = s.borderBottomColor = s.borderLeftColor = s.borderRightColor = new Color(0.43f, 0.88f, 0.88f, 0.8f);
            s.display = DisplayStyle.None;

            var title = new Label("DEBUG  (F10 to close)");
            title.style.color = new Color(0.43f, 0.88f, 0.88f);
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 4;
            Root.Add(title);
            _status = new Label();
            _status.style.color = Color.white;
            _status.style.marginBottom = 6;
            _status.style.whiteSpace = WhiteSpace.Normal;
            Root.Add(_status);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexShrink = 1;
            Root.Add(scroll);
            _body = scroll.contentContainer;
            parent.Add(Root);
        }

        public void Show(bool show)
        {
            Root.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (show) Root.BringToFront();
        }

        public void SetStatus(string text) => _status.text = text;

        /// <summary>A heading over the next row of buttons.</summary>
        public void Section(string title)
        {
            var label = new Label(title);
            label.style.color = new Color(0.98f, 0.63f, 0.2f);
            label.style.marginTop = 6;
            _body.Add(label);
        }

        /// <summary>A row of buttons: (text, action) pairs.</summary>
        public void Row(params (string Text, Action Press)[] buttons)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            foreach (var (text, press) in buttons)
            {
                var button = new Button(press) { text = text };
                button.style.flexGrow = 1;
                button.style.minWidth = 80;
                button.style.marginLeft = button.style.marginRight = 2;
                button.style.marginTop = button.style.marginBottom = 2;
                row.Add(button);
            }
            _body.Add(row);
        }
    }
}
