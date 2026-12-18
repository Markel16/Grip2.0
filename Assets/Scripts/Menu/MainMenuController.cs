using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class MainMenuController : MonoBehaviour
{
    [Header("Existing Menu Objects")]
    [SerializeField] private GameObject[] mainMenuElements;
    [SerializeField] private GameObject circuitMenuPanel;
    [SerializeField] private GameObject trackSelectionPanel;

    [Header("Existing Buttons")]
    [SerializeField] private Button playButton;
    [SerializeField] private Button openCircuitMenuButton;
    [SerializeField] private Button openTrackSelectionButton;
    [SerializeField] private Button backButton;
    [SerializeField] private Button exitButton;

    [Header("Track Selection")]
    [SerializeField] private TrackCarouselController trackCarousel;
    [SerializeField] private string defaultTrackSceneName = "CIrcuito1";

    [Header("Mando")]
    [Tooltip("Con mando: cruceta o stick para elegir botón, A para pulsarlo, B para volver atrás y LB / RB para cambiar de circuito.")]
    [SerializeField] private bool gamepadNavigation = true;

    [Header("Menú nuevo")]
    [Tooltip("Menú con estilo de carreras montado desde código (GripMainMenu): circuitos, ajustes de carrera y opciones. "
        + "Desmárcalo para volver a usar el menú antiguo de la escena.")]
    [SerializeField] private bool useNewMenu = true;

    private bool usingGamepad;

    private void Awake()
    {
        if (useNewMenu)
        {
            // El menú antiguo se queda en la escena, solo oculto.
            foreach (Transform child in transform)
            {
                child.gameObject.SetActive(false);
            }

            gameObject.AddComponent<GripMainMenu>();
            enabled = false;
            return;
        }

        ShowMainMenu();
    }

    private void Update()
    {
        if (!gamepadNavigation)
        {
            return;
        }

        Gamepad pad = Gamepad.current;
        if (pad != null && GamepadWasUsed(pad))
        {
            usingGamepad = true;
        }
        else if (Mouse.current != null && Mouse.current.delta.ReadValue().sqrMagnitude > 4f)
        {
            usingGamepad = false;
        }

        if (pad == null || !usingGamepad)
        {
            return;
        }

        // Con el ratón no hace falta tener un botón marcado, pero con el mando sí: si no hay ninguno (o se ha ocultado
        // al cambiar de panel), se marca el primero visible.
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem != null)
        {
            GameObject selected = eventSystem.currentSelectedGameObject;
            if (selected == null || !selected.activeInHierarchy)
            {
                Button first = FirstAvailableButton();
                if (first != null)
                {
                    eventSystem.SetSelectedGameObject(first.gameObject);
                }
            }
        }

        if (pad.buttonEast.wasPressedThisFrame)
        {
            GoBack();
        }

        if (trackCarousel != null && trackSelectionPanel != null && trackSelectionPanel.activeInHierarchy)
        {
            if (pad.leftShoulder.wasPressedThisFrame)
            {
                trackCarousel.ShowPreviousTrack();
            }

            if (pad.rightShoulder.wasPressedThisFrame)
            {
                trackCarousel.ShowNextTrack();
            }
        }
    }

    private static bool GamepadWasUsed(Gamepad pad)
    {
        return pad.leftStick.ReadValue().sqrMagnitude > 0.25f
            || pad.dpad.ReadValue().sqrMagnitude > 0.25f
            || pad.buttonSouth.wasPressedThisFrame
            || pad.buttonEast.wasPressedThisFrame
            || pad.startButton.wasPressedThisFrame
            || pad.leftShoulder.wasPressedThisFrame
            || pad.rightShoulder.wasPressedThisFrame;
    }

    private Button FirstAvailableButton()
    {
        Button[] candidates = { playButton, openTrackSelectionButton, openCircuitMenuButton, backButton, exitButton };
        foreach (Button button in candidates)
        {
            if (button != null && button.gameObject.activeInHierarchy && button.IsInteractable())
            {
                return button;
            }
        }

        return null;
    }

    private void OnEnable()
    {
        AddListener(playButton, StartSelectedTrack);
        AddListener(openCircuitMenuButton, OpenCircuitMenu);
        AddListener(openTrackSelectionButton, OpenTrackSelection);
        AddListener(backButton, GoBack);
        AddListener(exitButton, ExitGame);
    }

    private void OnDisable()
    {
        RemoveListener(playButton, StartSelectedTrack);
        RemoveListener(openCircuitMenuButton, OpenCircuitMenu);
        RemoveListener(openTrackSelectionButton, OpenTrackSelection);
        RemoveListener(backButton, GoBack);
        RemoveListener(exitButton, ExitGame);
    }

    public void ShowMainMenu()
    {
        SetMainMenuElementsActive(true);
        SetActive(circuitMenuPanel, false);
        SetActive(trackSelectionPanel, false);
    }

    public void OpenCircuitMenu()
    {
        SetMainMenuElementsActive(false);
        SetActive(circuitMenuPanel, true);
        SetActive(trackSelectionPanel, false);
    }

    public void OpenTrackSelection()
    {
        if (circuitMenuPanel == null || trackSelectionPanel == null)
        {
            Debug.LogWarning("Assign the circuit and track-selection panels in the Inspector.", this);
            return;
        }

        SetMainMenuElementsActive(false);
        SetActive(circuitMenuPanel, true);
        SetActive(trackSelectionPanel, true);
    }

    public void GoBack()
    {
        if (trackSelectionPanel != null && trackSelectionPanel.activeSelf)
        {
            SetActive(trackSelectionPanel, false);
            return;
        }

        ShowMainMenu();
    }

    public void StartSelectedTrack()
    {
        string sceneName = trackCarousel != null && !string.IsNullOrWhiteSpace(trackCarousel.SelectedSceneName)
            ? trackCarousel.SelectedSceneName
            : defaultTrackSceneName;

        if (string.IsNullOrWhiteSpace(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError($"Track scene '{sceneName}' is not enabled in Build Settings.", this);
            return;
        }

        SceneManager.LoadScene(sceneName);
    }

    public void ExitGame()
    {
        Application.Quit();
    }

    private void SetMainMenuElementsActive(bool isActive)
    {
        if (mainMenuElements == null)
        {
            return;
        }

        foreach (GameObject menuElement in mainMenuElements)
        {
            SetActive(menuElement, isActive);
        }
    }

    private static void SetActive(GameObject target, bool isActive)
    {
        if (target != null)
        {
            target.SetActive(isActive);
        }
    }

    private static void AddListener(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button != null)
        {
            button.onClick.AddListener(action);
        }
    }

    private static void RemoveListener(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button != null)
        {
            button.onClick.RemoveListener(action);
        }
    }
}