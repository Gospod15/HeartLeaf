using UnityEngine;
using UnityEngine.Events;

public class NPCInteractable : MonoBehaviour, IInteractable
{
    [SerializeField] private string npcDisplayName = "Villager";
    [SerializeField] private string interactionPrompt = "Talk";
    [SerializeField] private DialogueData defaultDialogue;
    [SerializeField] private bool facePlayerOnInteract = true;

    public UnityEvent<string> onDialogueAction;

    private SpriteRenderer spriteRenderer;

    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrEmpty(npcDisplayName))
            {
                return npcDisplayName;
            }
            if (defaultDialogue != null)
            {
                return defaultDialogue.npcName;
            }
            return string.Empty;
        }
    }

    public string InteractionPrompt
    {
        get
        {
            if (!string.IsNullOrEmpty(interactionPrompt))
            {
                return $"{interactionPrompt} ({DisplayName})";
            }
            return DisplayName;
        }
    }

    private void Awake()
    {
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();
    }

    public bool CanInteract(GameObject interactor)
    {
        if (defaultDialogue == null || DialogueManager.Instance == null)
        {
            return false;
        }
        return DialogueManager.Instance.CanStartDialogue();
    }

    public void Interact(GameObject interactor)
    {
        if (!CanInteract(interactor))
        {
            return;
        }

        DialogueManager.Instance.StartDialogue(defaultDialogue, this);
    }

    public void SetDialogue(DialogueData newDialogue)
    {
        defaultDialogue = newDialogue;
    }

    public void TriggerAction(string actionId)
    {
        if (!string.IsNullOrEmpty(actionId))
        {
            onDialogueAction?.Invoke(actionId);
        }
    }
}