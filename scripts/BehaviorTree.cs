using System.Collections.Generic;

// =====================================================================================================
// BehaviorTree — the building blocks of a behaviour tree (the enemy soldier AI, "layer 3").
//
// A tree is a set of small steps ("nodes"). Each time a soldier thinks, the tree is asked to Tick: it runs
// from the top and every node answers with one of three results:
//   Success  - this did what it should (or the condition is true)
//   Failure  - this can't do it (or the condition is false)
//   Running  - this is working on it (a walk that isn't finished)
//
// Two kinds of node join other nodes together:
//   Selector - tries its children in order and stops at the first one that does NOT fail.
//              ("do the first thing that works")
//   Sequence - runs its children in order and stops at the first one that does NOT succeed.
//              ("all of these must work, in this order")
// All other nodes are "leaves": conditions (questions) and actions (things a soldier does). They live in
// SoldierTree.cs.
//
// Nodes keep no memory of their own, so ONE tree is shared by every soldier; anything a soldier needs to
// remember is stored on the Soldier or its Squad.
// =====================================================================================================
public enum BtStatus
{
    Success,
    Failure,
    Running,
}

public abstract class BtNode
{
    public abstract BtStatus Tick(Soldier soldier, Main main);
}

public class BtSelector : BtNode
{
    private readonly List<BtNode> _children = new List<BtNode>();

    // Adds a child at the end and returns this selector, so calls can be chained.
    public BtSelector Add(BtNode child)
    {
        _children.Add(child);
        return this;
    }

    public override BtStatus Tick(Soldier soldier, Main main)
    {
        foreach (BtNode child in _children)
        {
            BtStatus result = child.Tick(soldier, main);
            if (result != BtStatus.Failure) return result;
        }
        return BtStatus.Failure;
    }
}

public class BtSequence : BtNode
{
    private readonly List<BtNode> _children = new List<BtNode>();

    public BtSequence Add(BtNode child)
    {
        _children.Add(child);
        return this;
    }

    public override BtStatus Tick(Soldier soldier, Main main)
    {
        foreach (BtNode child in _children)
        {
            BtStatus result = child.Tick(soldier, main);
            if (result != BtStatus.Success) return result;
        }
        return BtStatus.Success;
    }
}
