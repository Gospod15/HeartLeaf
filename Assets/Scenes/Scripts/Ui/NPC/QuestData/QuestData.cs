using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class QuestRewardItem //Дата предмету який буде використано на винагороді
{
    public ItemData item;
    public int amount = 1;
}

[CreateAssetMenu(fileName = "NewQuest", menuName = "Dialogue/Quest Data")]
public class QuestData : ScriptableObject //Сама дата квесту для створення квестів
{
    public string questId;
    public string questTitle;

    [Header("Completion Requirements")]
    public ItemData requiredItem;
    public int requiredAmount = 1;

    [Header("Rewards")]
    public List<QuestRewardItem> rewardItems = new List<QuestRewardItem>();
}