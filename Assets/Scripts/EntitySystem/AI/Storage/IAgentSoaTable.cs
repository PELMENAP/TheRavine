// A table whose rows are indexed by EntityModel.ManagerIndex and must follow the swap-back removal of an agent.
// Row `last` moves into row `index` (index may equal last); the table then resets row `last`. A table must not
// read another table during the call: the registry calls the tables one after another in registration order.
public interface IAgentSoaTable
{
    void RemoveSwapBack(int index, int last);
}
