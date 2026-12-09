using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
#endif

public enum QuestState
{
    NotStarted,
    InProgress,
    Completed
}

public class QuestManager : MonoBehaviour
{
    public static QuestManager Instance { get; private set; }

    [SerializeField] private List<QuestData> allQuests = new List<QuestData>();

    private readonly Dictionary<string, QuestState> questStates = new Dictionary<string, QuestState>();
    private DialogueManager boundDialogueManager;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void AutoBootstrap()
    {
        if (Instance == null)
        {
            GameObject go = new GameObject("QuestManager (Auto)");
            go.AddComponent<QuestManager>();
        }
    }

    private void Awake() // захист від дублікатів
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        AutoLoadAllQuests();
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        UnsubscribeFromDialogueManager();
    }

    private void Update()
    {
        if (DialogueManager.Instance != null && boundDialogueManager != DialogueManager.Instance)
        {
            BindToDialogueManager();
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        BindToDialogueManager();
    }

    public void BindToDialogueManager()
    {
        if (DialogueManager.Instance == null) return;

        // Очищення попередніх підписок
        UnsubscribeFromDialogueManager();

        // Збереження посилання та реєстрація обробників умов і подій діалогу
        boundDialogueManager = DialogueManager.Instance;
        boundDialogueManager.CustomConditionEvaluator = EvaluateQuestCondition;
        boundDialogueManager.OnGlobalDialogueAction += HandleDialogueAction;
    }

    private void UnsubscribeFromDialogueManager()
    {
        if (boundDialogueManager != null)
        {
            boundDialogueManager.OnGlobalDialogueAction -= HandleDialogueAction;
            boundDialogueManager = null;
        }
    }

    public void AutoLoadAllQuests()
    {
        HashSet<string> loadedIds = new HashSet<string>();

        for (int i = 0; i < allQuests.Count; i++) //readed
        {
            if (allQuests[i] != null && !string.IsNullOrEmpty(allQuests[i].questId))
            {
                loadedIds.Add(allQuests[i].questId);
            }
        }

        QuestData[] resourceQuests = Resources.LoadAll<QuestData>("Quests"); //loaded
        for (int i = 0; i < resourceQuests.Length; i++)
        {
            QuestData q = resourceQuests[i];
            if (q != null && !string.IsNullOrEmpty(q.questId) && !loadedIds.Contains(q.questId))
            {
                allQuests.Add(q);
                loadedIds.Add(q.questId);
            }
        }

#if UNITY_EDITOR // завантаження в юніті через редактор
        string[] guids = AssetDatabase.FindAssets("t:QuestData", new[] { "Assets/Scenes/Scripts/Dialogs/Quests" });
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            QuestData q = AssetDatabase.LoadAssetAtPath<QuestData>(path);
            if (q != null && !string.IsNullOrEmpty(q.questId) && !loadedIds.Contains(q.questId))
            {
                allQuests.Add(q);
                loadedIds.Add(q.questId);
            }
        }
#endif
    }

    public QuestState GetQuestState(string questId)
    {
        if (string.IsNullOrEmpty(questId)) return QuestState.NotStarted;
        return questStates.TryGetValue(questId, out QuestState state) ? state : QuestState.NotStarted; //отримання з словника
    }

    public QuestData GetQuestData(string questId)
    {
        for (int i = 0; i < allQuests.Count; i++)
        {
            if (allQuests[i] != null && allQuests[i].questId == questId)
                return allQuests[i];
        }
        return null;
    }

    public bool HasRequiredItems(string questId)
    {
        QuestData quest = GetQuestData(questId);
        if (quest == null || quest.requiredItem == null || InventoryManager.instance == null)
            return false;

        return InventoryManager.instance.HasItem(quest.requiredItem, quest.requiredAmount);
    }

    public bool IsReadyToTurnIn(string questId)
    {
        if (GetQuestState(questId) != QuestState.InProgress) return false;
        return HasRequiredItems(questId);
    }

    public void StartQuest(string questId)
    {
        if (string.IsNullOrEmpty(questId)) return;

        if (GetQuestState(questId) == QuestState.NotStarted)
        {
            questStates[questId] = QuestState.InProgress;
        }
    }

    public bool CompleteQuest(string questId)
    {
        if (!IsReadyToTurnIn(questId)) return false;

        QuestData quest = GetQuestData(questId);
        if (quest == null || InventoryManager.instance == null) return false;

        InventoryManager.instance.RemoveItem(quest.requiredItem, quest.requiredAmount);

        for (int i = 0; i < quest.rewardItems.Count; i++)
        {
            QuestRewardItem reward = quest.rewardItems[i];
            if (reward.item != null && reward.amount > 0)
            {
                InventoryManager.instance.AddItem(reward.item, reward.amount);
            }
        }

        questStates[questId] = QuestState.Completed;
        return true;
    }

    public bool AcceptAndCompleteQuest(string questId)
    {
        StartQuest(questId);
        return CompleteQuest(questId);
    }

    public bool EvaluateQuestCondition(DialogueCondition cond) //Інкапсуляція логіки, масштабованість (questI)
    {
        // Отримуємо назву квесту, який потрібно перевірити
        string questId = cond.stringParam;

        // Визначаємо, на якому етапі зараз знаходиться гравець, щоб показати потрібну фразу NPC
        switch (cond.type)
        {
            // Квест ще не брали пропонуємо завдання
            case ConditionType.QuestNotStarted:
                return GetQuestState(questId) == QuestState.NotStarted;

            // Квест уже взято нагадуємо, що потрібно зібрати
            case ConditionType.QuestInProgress:
                return GetQuestState(questId) == QuestState.InProgress;

            // Квест активний і в рюкзаку вже вистачає речей дозволяємо здати завдання
            case ConditionType.QuestReadyToTurnIn:
                return IsReadyToTurnIn(questId); //Прямий зв'язок з інвентарем

            // Квест уже виконано NPC дякує
            case ConditionType.QuestCompleted:
                return GetQuestState(questId) == QuestState.Completed;

            default:
                return false;
        }
    }

    public void HandleDialogueAction(string actionId, NPCInteractable npc)
    {
        if (string.IsNullOrEmpty(actionId)) return;

        if (actionId.StartsWith("start_quest:"))
        {
            string questId = actionId.Substring("start_quest:".Length).Trim();
            StartQuest(questId);
        }
        else if (actionId.StartsWith("complete_quest:"))
        {
            string questId = actionId.Substring("complete_quest:".Length).Trim();
            CompleteQuest(questId);
        }
        else if (actionId.StartsWith("accept_and_complete:"))
        {
            string questId = actionId.Substring("accept_and_complete:".Length).Trim();
            AcceptAndCompleteQuest(questId);
        }
    }
}