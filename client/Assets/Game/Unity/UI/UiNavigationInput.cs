using System.Collections.Generic;
using Game.Core.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class UiNavigationInput : MonoBehaviour
    {
        private readonly Dictionary<IScreen, GameObject> _remembered = new Dictionary<IScreen, GameObject>();
        private ScreenNavigator _navigator;
        private BattleRunner _battle;
        private BattlePageView _battlePage;
        private Transform _scope;
        private GameObject _keyboardFocus;
        private Image _focusRing;

        private void Awake()
        {
            _battle = GetComponent<BattleRunner>();
            _battlePage = GetComponent<BattlePageView>();
        }

        private void OnDestroy()
        {
            if (_navigator != null) _navigator.Navigated -= OnNavigated;
        }

        private void OnNavigated(object sender, NavigationEventArgs change)
        {
            var events = EventSystem.current;
            GameObject selected = events != null ? events.currentSelectedGameObject : null;
            if (change.PreviousScreen is UnityScreenBase previous && previous != null)
            {
                if (change.Action == NavigationActionType.Push && Contains(previous.transform, selected))
                    _remembered[previous] = selected;
                else
                    _remembered.Remove(previous);
            }
            _scope = null;
            RefreshFocus(change.Action == NavigationActionType.Pop || change.Action == NavigationActionType.PopToRoot);
        }

        internal static void RouteLegacyEscape(UnityScreenBase screen)
        {
            if (!Input.GetKeyDown(KeyCode.Escape)) return;
            var navigator = GameServices.Navigator;
            var router = FindAnyObjectByType<UiNavigationInput>();
            if (router != null && router.isActiveAndEnabled &&
                (navigator?.CurrentScreen != null || router.BattleIsShowing)) return;
            if (navigator?.CurrentScreen == null) screen.OnBackRequested();
            else if (ReferenceEquals(navigator.CurrentScreen, screen)) navigator.HandleBackRequest();
        }

        internal static bool HasActiveRouter()
        {
            var router = FindAnyObjectByType<UiNavigationInput>();
            return router != null && router.isActiveAndEnabled;
        }

        private bool BattleIsShowing => _battle != null && _battle.Sim != null;

        private void Update()
        {
            if (_battle == null) _battle = GetComponent<BattleRunner>();
            if (_battlePage == null && BattleIsShowing) _battlePage = GetComponent<BattlePageView>();
            if (!ReferenceEquals(_navigator, GameServices.Navigator))
            {
                if (_navigator != null) _navigator.Navigated -= OnNavigated;
                _navigator = GameServices.Navigator;
                if (_navigator != null) _navigator.Navigated += OnNavigated;
                _remembered.Clear();
                _scope = null;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (BattleIsShowing)
                {
                    if (_battlePage != null) _battlePage.HandleKeyCode(KeyCode.Escape);
                }
                else _navigator?.HandleBackRequest();
            }

            RefreshFocus(restore: true);
            if (_scope == null || EventSystem.current == null) return;
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                bool reverse = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                MoveTab(reverse);
            }
        }

        private void LateUpdate()
        {
            RefreshFocus(restore: true);
            var events = EventSystem.current;
            UpdateFocusRing(_scope != null && events != null ? events.currentSelectedGameObject : null);
        }

        private void RefreshFocus(bool restore)
        {
            var current = _navigator?.CurrentScreen as UnityScreenBase;
            bool battleShowing = BattleIsShowing;
            Transform scope = battleShowing
                ? (_battlePage != null ? _battlePage.ResultFocusScope : null)
                : (current != null ? current.FocusScope : null);
            if (scope != null && !scope.gameObject.activeInHierarchy) scope = null;
            EventSystem events = EventSystem.current;
            if (events == null) return;

            GameObject selected = events.currentSelectedGameObject;
            if (_scope == scope && (IsUsable(scope, selected) || (scope == null && selected == null))) return;
            _scope = scope;
            if (_scope == null)
            {
                UpdateFocusRing(null);
                events.SetSelectedGameObject(null);
                return;
            }

            GameObject preferred = null;
            if (!battleShowing && restore && current != null) _remembered.TryGetValue(current, out preferred);
            if (!IsUsable(scope, preferred))
            {
                var defaultControl = battleShowing ? _battlePage.DefaultResultFocus : current.DefaultFocus;
                preferred = defaultControl != null ? defaultControl.gameObject : null;
            }
            if (!IsUsable(scope, preferred))
            {
                foreach (var control in scope.GetComponentsInChildren<Selectable>())
                {
                    if (!control.IsInteractable()) continue;
                    preferred = control.gameObject;
                    break;
                }
            }
            if (IsUsable(scope, preferred)) events.SetSelectedGameObject(preferred);
            else events.SetSelectedGameObject(null);
        }

        private void MoveTab(bool reverse)
        {
            var controls = _scope.GetComponentsInChildren<Selectable>();
            if (controls.Length == 0) return;
            var events = EventSystem.current;
            var selected = events.currentSelectedGameObject;
            int index = System.Array.FindIndex(controls, candidate => candidate.gameObject == selected);
            if (index < 0 && reverse) index = 0;
            int step = reverse ? -1 : 1;
            for (int i = 0; i < controls.Length; i++)
            {
                index = (index + step + controls.Length) % controls.Length;
                if (!controls[index].IsInteractable()) continue;
                events.SetSelectedGameObject(controls[index].gameObject);
                return;
            }
        }

        private void UpdateFocusRing(GameObject selected)
        {
            if (selected == _keyboardFocus && _focusRing != null) return;
            _keyboardFocus = selected;
            if (selected == null)
            {
                if (_focusRing != null) _focusRing.gameObject.SetActive(false);
                return;
            }
            if (_focusRing == null)
            {
                var ring = new GameObject("KeyboardFocus", typeof(RectTransform), typeof(Image));
                _focusRing = ring.GetComponent<Image>();
                _focusRing.raycastTarget = false;
                _focusRing.sprite = UiTheme.GetSoftRoundedPanelSprite(Color.clear, Color.clear, UiTheme.HairlineFocus, 12, 128, 3f);
                _focusRing.type = Image.Type.Sliced;
            }
            var rect = _focusRing.rectTransform;
            rect.SetParent(selected.transform, false);
            rect.SetAsLastSibling();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(-3f, -3f);
            rect.offsetMax = new Vector2(3f, 3f);
            _focusRing.gameObject.SetActive(true);
        }

        private static bool Contains(Transform scope, GameObject item)
        {
            return scope != null && item != null && item.transform.IsChildOf(scope);
        }

        private static bool IsUsable(Transform scope, GameObject item)
        {
            return Contains(scope, item) && item.activeInHierarchy &&
                   item.TryGetComponent<Selectable>(out var control) && control.IsInteractable();
        }
    }
}
