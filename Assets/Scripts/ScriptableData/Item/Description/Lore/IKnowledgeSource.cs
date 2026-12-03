namespace TheRavine.Lore
{
    public interface IKnowledgeSource
    {
        KnowledgeLevel Get(ulong observerId, string itemId, string facetId, int facetRank, in PlayerContext observer);
    }

    public sealed class ExpertiseKnowledgeSource : IKnowledgeSource
    {
        private readonly ItemDescriptionRules _rules;

        public ExpertiseKnowledgeSource(ItemDescriptionRules rules)
        {
            _rules = rules;
        }

        public KnowledgeLevel Get(ulong observerId, string itemId, string facetId, int facetRank, in PlayerContext observer)
        {
            switch (_rules.ExpertiseTier(observer.Expertise))
            {
                case ItemDescriptionRules.TierExpert:
                    return KnowledgeLevel.Known;
                case ItemDescriptionRules.TierFamiliar:
                    return facetRank == 0 ? KnowledgeLevel.Known : KnowledgeLevel.Partial;
                case ItemDescriptionRules.TierHeard:
                    return facetRank == 0 ? KnowledgeLevel.Rumor : KnowledgeLevel.Wrong;
                default:
                    return facetRank == 0 ? KnowledgeLevel.Wrong : KnowledgeLevel.Wonder;
            }
        }
    }
}
