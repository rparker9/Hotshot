using System.Collections.Generic;
using UnityEngine;
using Hotshot.Characters;
using Hotshot.Combat;

namespace Hotshot.UI
{
    /// <summary>
    /// The teammate list (left, above health): every other player, their health out of 100, or REVIVING / DOWNED /
    /// DEAD. Rows are copies of a hidden template, made as players join and reused.
    /// </summary>
    public sealed partial class HudController
    {
        [Header("Teammates")]
        [Tooltip("Where the rows go (a vertical layout).")]
        [SerializeField] private RectTransform teammateList;
        [Tooltip("A hidden row under the list: copied for each teammate.")]
        [SerializeField] private HudTeammateRow teammateTemplate;

        private const int ValueDowned = -1, ValueReviving = -2, ValueDead = -3;

        private readonly List<HudTeammateRow> _rows = new();
        private readonly List<CharacterLife> _mates = new();
        private static readonly System.Comparison<CharacterLife> ByClient = (a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId);

        private void UpdateTeammates()
        {
            if (teammateList == null || teammateTemplate == null || theme == null) return;

            _mates.Clear();
            foreach (CharacterLife life in CharacterLife.All)
                if (life != null && life.IsSpawned && life.GoesDown && life != _life) _mates.Add(life);
            _mates.Sort(ByClient);

            while (_rows.Count < _mates.Count)
            {
                HudTeammateRow row = Instantiate(teammateTemplate, teammateList);
                row.name = $"Teammate {_rows.Count + 1}";
                _rows.Add(row);
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                HudTeammateRow row = _rows[i];
                bool show = i < _mates.Count;
                SetActive(row.gameObject, show);
                if (show) ShowTeammate(row, _mates[i]);
            }
        }

        private void ShowTeammate(HudTeammateRow row, CharacterLife mate)
        {
            string name = mate.Root.DisplayName;
            if (!ReferenceEquals(name, row.ShownName) && name != row.ShownName)
            {
                row.ShownName = name;
                if (row.nameText != null) row.nameText.text = name.ToUpperInvariant();
            }

            int value;
            if (mate.IsDead) value = ValueDead;
            else if (mate.BeingRevived) value = ValueReviving;
            else if (mate.IsDowned) value = ValueDowned;
            else
            {
                Health health = mate.Root.Health;
                float share = health != null && health.Max > 0f ? health.Current / health.Max : 0f;
                value = share <= 0f ? 0 : Mathf.Max(1, Mathf.RoundToInt(share * 100f));
            }
            if (row.valueText != null)
            {
                if (value != row.ShownValue)   // the text only when it changes
                {
                    row.ShownValue = value;
                    switch (value)
                    {
                        case ValueDead: row.valueText.text = "DEAD"; break;
                        case ValueReviving: row.valueText.text = "REVIVING"; break;
                        case ValueDowned: row.valueText.text = "DOWNED"; break;
                        default: row.valueText.SetText("{0}", value); break;
                    }
                }
                // The colour every frame (free if unchanged), so theme edits show at once.
                row.valueText.color = value switch
                {
                    ValueDead => theme.textDim,
                    ValueReviving => theme.text,
                    ValueDowned => theme.danger,
                    _ => value < lowHealth * 100f ? theme.danger : theme.text,
                };
            }
            if (row.box != null)
                row.box.color = value == ValueDowned ? new Color(theme.danger.r, theme.danger.g, theme.danger.b, 0.35f) : theme.box;
        }
    }
}
