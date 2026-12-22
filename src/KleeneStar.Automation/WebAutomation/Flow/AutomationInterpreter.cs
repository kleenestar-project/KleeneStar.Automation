using KleeneStar.Core;
using KleeneStar.Model.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using ObjectEntity = KleeneStar.Model.Entities.Object;

namespace KleeneStar.Automation.WebAutomation.Flow
{
    /// <summary>
    /// Runs the flow of one job.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Replay.</b> Whatever a statement decides is written to the job's journal before the
    /// next action runs, and a resumed job reads it back instead of deciding again: it takes the
    /// same branches over the same items with the same values and continues with the first
    /// action not yet done. Deciding again would read an object the job's own actions have
    /// changed since - a rule that moved an object out of <c>Open</c> and then failed would,
    /// asked again whether the object is open, skip the rest of its work.
    /// </para>
    /// <para>
    /// <b>Actions.</b> Every action is counted in the order it runs; its position in that order
    /// is the action's creation key (<see cref="AutomationActionContext.IdempotencyKey"/>), which
    /// for a flow without branches is the line's position as before. Before an action the job's
    /// object must still be in the rule's scope, and the action's own object - the item of a
    /// loop - within the rule's reach; an item outside it is skipped and logged.
    /// </para>
    /// <para>
    /// <b>Limits.</b> A loop runs over at most <see cref="MaxItems"/> items and a job executes
    /// at most <see cref="MaxStatements"/> statements: a flow is a reaction, not a batch run.
    /// </para>
    /// </remarks>
    internal sealed class AutomationInterpreter
    {
        /// <summary>
        /// How many items a loop runs over at most.
        /// </summary>
        public const int MaxItems = 200;

        /// <summary>
        /// How many statements one job executes at most.
        /// </summary>
        public const int MaxStatements = 5_000;

        private readonly AutomationRunContext _run;
        private readonly AutomationJournal _journal;
        private readonly Dictionary<string, object> _variables = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<AutomationJobStep> _pending = [];
        private readonly AutomationMap _event;
        private readonly int _legacyCompleted;
        private int _ordinal;
        private int _executed;

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="run">The job and what the interpreter asks its manager.</param>
        public AutomationInterpreter(AutomationRunContext run)
        {
            _run = run;
            _journal = new AutomationJournal(run.Job.Journal);
            _event = AutomationEventSnapshot.Read(run.Job.Event);

            // a job of the first version counted its finished lines and kept no journal: the
            // first that many actions are done
            _legacyCompleted = _journal.IsNew ? run.Job.CompletedActions : 0;
        }

        /// <summary>
        /// Runs the flow to its end.
        /// </summary>
        /// <param name="flow">The flow.</param>
        /// <exception cref="AutomationStopException">A <c>stop</c> ended the flow, or the job's
        /// object left the rule's scope.</exception>
        /// <exception cref="AutomationLostException">Another worker holds the job now.</exception>
        public void Run(AutomationFlow flow)
        {
            Block(flow.Statements, new Frame(null, string.Empty, null, null, null));
        }

        /// <summary>
        /// Gets the log entries not written yet, and forgets them.
        /// </summary>
        /// <returns>The entries.</returns>
        public IReadOnlyCollection<AutomationJobStep> TakePending()
        {
            var pending = _pending.ToList();

            _pending.Clear();

            return pending;
        }

        /// <summary>
        /// Writes the journal into the job.
        /// </summary>
        public void Record()
        {
            _run.Job.Journal = _journal.Serialize();
        }

        /// <summary>
        /// Adds a log entry for the failure of a statement, before the job is retried.
        /// </summary>
        /// <param name="error">The failure.</param>
        public void LogFailure(Exception error)
        {
            var current = _currentStatement;

            Log(current?.Path, current?.Line ?? 0, current?.Kind ?? "flow", current?.ObjectId, AutomationStepOutcome.Failed, error.Message);
        }

        /// <summary>
        /// The statement running, for the log of a failure.
        /// </summary>
        private (string Path, int Line, string Kind, Guid? ObjectId)? _currentStatement;

        /// <summary>
        /// Runs the statements of a block.
        /// </summary>
        private void Block(IEnumerable<AutomationStatement> statements, Frame frame)
        {
            foreach (var statement in statements)
            {
                if (++_executed > MaxStatements)
                {
                    throw new InvalidOperationException($"The flow executed more than {MaxStatements} statements and was stopped.");
                }

                var path = frame.Prefix + statement.Line;

                switch (statement)
                {
                    case AutomationActionStatement action:
                        Action(action, path, frame);
                        break;

                    case AutomationIfStatement @if:
                        If(@if, path, frame);
                        break;

                    case AutomationForEachStatement loop:
                        ForEach(loop, path, frame);
                        break;

                    case AutomationLetStatement let:
                        Let(let, path, frame);
                        break;

                    case AutomationStopStatement stop:
                        Stop(stop, path, frame);
                        break;
                }
            }
        }

        /// <summary>
        /// Runs an action, unless the journal says it is done.
        /// </summary>
        private void Action(AutomationActionStatement statement, string path, Frame frame)
        {
            var ordinal = _ordinal++;

            if (_journal.IsDone(path))
            {
                return;
            }

            if (ordinal < _legacyCompleted)
            {
                // the count is only read while there is no journal; once this run writes one,
                // the next must find the action there, or it would run again
                _journal.Done(path);

                return;
            }

            // the job must still be this worker's before it acts again
            if (!_run.Holds())
            {
                throw new AutomationLostException();
            }

            // current scope after any move or removal since the previous action
            var @object = CoreHub.ObjectManager.GetObject(_run.Job.ObjectId);

            if (!_run.InScope(@object))
            {
                throw new AutomationStopException(AutomationJobState.Skipped, null);
            }

            var target = frame.TargetId is Guid targetId ? CoreHub.ObjectManager.GetObject(targetId) : @object;
            var action = AutomationHub.AutomationActionManager.Get(statement.Key)
                ?? throw new InvalidOperationException($"Line {statement.Line}: unknown action '{statement.Key}'.");

            _currentStatement = (path, statement.Line, statement.Key, target?.Id);

            if (target is null || (frame.TargetId is not null && !_run.InReach(target)))
            {
                Log(path, statement.Line, statement.Key, target?.Id ?? frame.TargetId, AutomationStepOutcome.Skipped,
                    target is null ? "The object is gone." : "The object is outside the rule's reach.");
                Done(path);

                return;
            }

            var argument = statement.Template.Render(Evaluation(frame, @object));

            action.Execute(new AutomationActionContext
            {
                Object = target,
                Rule = _run.Rule,
                Job = _run.Job,
                ActorId = _run.ActorId,
                Index = ordinal,
                Path = path
            }, argument);

            Log(path, statement.Line, statement.Key, target.Id, AutomationStepOutcome.Done, $"{statement.Key} {argument}".Trim());
            Done(path);
        }

        /// <summary>
        /// Marks an action done and writes the progress, or stops when the job is lost.
        /// </summary>
        private void Done(string path)
        {
            _journal.Done(path);
            _run.Job.CompletedActions++;
            Record();

            if (!_run.Save(TakePending()))
            {
                throw new AutomationLostException();
            }

            _currentStatement = null;
        }

        /// <summary>
        /// Takes the branch an <c>if</c> chooses, or the one it chose before.
        /// </summary>
        private void If(AutomationIfStatement statement, string path, Frame frame)
        {
            if (!_journal.TryGet(path, out var recorded))
            {
                _currentStatement = (path, statement.Line, "if", frame.TargetId ?? _run.Job.ObjectId);

                var @object = CoreHub.ObjectManager.GetObject(_run.Job.ObjectId);
                var evaluation = Evaluation(frame, @object);
                var chosen = -1;

                for (var i = 0; i < statement.Branches.Count; i++)
                {
                    if (AutomationValues.IsTrue(statement.Branches[i].Condition.Evaluate(evaluation)))
                    {
                        chosen = i;
                        break;
                    }
                }

                if (chosen < 0 && statement.Else is not null)
                {
                    chosen = statement.Branches.Count;
                }

                recorded = (decimal)chosen;
                _journal.Set(path, recorded);

                Log(path, statement.Line, "if", frame.TargetId ?? _run.Job.ObjectId, AutomationStepOutcome.Decided, chosen < 0
                    ? "No condition holds."
                    : chosen < statement.Branches.Count
                        ? $"The condition on line {statement.Branches[chosen].Line} holds."
                        : $"No condition holds; the 'else' on line {statement.ElseLine} runs.");
            }

            var branch = (int)(AutomationValues.ToNumber(recorded) ?? -1);

            if (branch >= 0 && branch < statement.Branches.Count)
            {
                Block(statement.Branches[branch].Body, frame);
            }
            else if (branch == statement.Branches.Count && statement.Else is not null)
            {
                Block(statement.Else, frame);
            }
        }

        /// <summary>
        /// Runs a loop over the items it took, or took before.
        /// </summary>
        private void ForEach(AutomationForEachStatement statement, string path, Frame frame)
        {
            if (!_journal.TryGetItems(path, out var items))
            {
                _currentStatement = (path, statement.Line, "for each", frame.TargetId ?? _run.Job.ObjectId);

                var taken = Items(statement, frame);

                _journal.Set(path, taken);
                Log(path, statement.Line, "for each", frame.TargetId ?? _run.Job.ObjectId, AutomationStepOutcome.Decided,
                    $"{taken.Count} item{(taken.Count == 1 ? string.Empty : "s")} in '{statement.Collection}'.");
                items = [.. taken.Select(x => (x, x is ObjectEntity o ? o.Id : (Guid?)null))];
            }

            for (var i = 0; i < items.Count; i++)
            {
                var (item, objectId) = items[i];

                // over objects, the actions act on the item - also on one that is gone since the
                // loop started, whose actions are then skipped and logged
                Block(statement.Body, new Frame(frame, $"{path}#{i}/", statement.Variable, item, objectId ?? frame.TargetId));
            }
        }

        /// <summary>
        /// Takes the items of a loop from its collection.
        /// </summary>
        private List<object> Items(AutomationForEachStatement statement, Frame frame)
        {
            var collection = AutomationHub.AutomationCollectionManager?.Get(statement.Collection)
                ?? throw new InvalidOperationException($"Line {statement.Line}: unknown collection '{statement.Collection}'.");
            var @object = CoreHub.ObjectManager.GetObject(_run.Job.ObjectId);
            var evaluation = Evaluation(frame, @object);
            var target = frame.TargetId is Guid targetId ? CoreHub.ObjectManager.GetObject(targetId) : @object;

            if (target is null)
            {
                return [];
            }

            object argument = collection.ExpressionArgument
                ? AutomationExpression.Parse(statement.Argument).Evaluate(evaluation)
                : AutomationTemplate.Parse(statement.Argument).Render(evaluation);

            var context = new AutomationCollectionContext
            {
                Target = target,
                Rule = _run.Rule,
                WorkspaceId = @object?.WorkspaceId ?? _run.Rule.WorkspaceId,
                Limit = MaxItems
            };

            IEnumerable<object> items = collection.Items(context, argument) ?? [];

            if (statement.Filter is not null)
            {
                var predicate = AutomationWql.Compile(AutomationTemplate.Parse(statement.Filter).Render(evaluation));

                items = items.Where(x => x is ObjectEntity o && predicate(o));
            }

            var list = items.Take(MaxItems + 1).ToList();

            if (list.Count > MaxItems)
            {
                throw new InvalidOperationException($"Line {statement.Line}: '{statement.Collection}' has more than {MaxItems} items; narrow it with 'where'.");
            }

            return list;
        }

        /// <summary>
        /// Binds a variable to its value, or to the value it was bound to before.
        /// </summary>
        private void Let(AutomationLetStatement statement, string path, Frame frame)
        {
            if (!_journal.TryGet(path, out var value))
            {
                _currentStatement = (path, statement.Line, "let", frame.TargetId ?? _run.Job.ObjectId);

                value = statement.Expression.Evaluate(Evaluation(frame, CoreHub.ObjectManager.GetObject(_run.Job.ObjectId)));
                _journal.Set(path, value);

                Log(path, statement.Line, "let", frame.TargetId ?? _run.Job.ObjectId, AutomationStepOutcome.Decided,
                    $"{statement.Variable} = {Shorten(AutomationValues.ToText(value), 200)}");

                // the value read again from the journal, so a first run and a resumed one see
                // the same: entities as references, numbers as numbers
                value = AutomationJournal.FromNode(AutomationJournal.ToNode(value));
            }

            _variables[statement.Variable] = value;
        }

        /// <summary>
        /// Ends the flow.
        /// </summary>
        private void Stop(AutomationStopStatement statement, string path, Frame frame)
        {
            var message = statement.Message.Render(Evaluation(frame, CoreHub.ObjectManager.GetObject(_run.Job.ObjectId)));
            var state = statement.Kind switch
            {
                AutomationStopKind.Skip => AutomationJobState.Skipped,
                AutomationStopKind.Fail => AutomationJobState.Failed,
                _ => AutomationJobState.Succeeded
            };

            Log(path, statement.Line, "stop", frame.TargetId ?? _run.Job.ObjectId, AutomationStepOutcome.Stopped,
                string.IsNullOrWhiteSpace(message) ? state.ToString() : message);

            throw new AutomationStopException(state, string.IsNullOrWhiteSpace(message) ? null : message);
        }

        /// <summary>
        /// Builds what an expression may read at a statement.
        /// </summary>
        private AutomationEvaluation Evaluation(Frame frame, ObjectEntity @object)
        {
            return new AutomationEvaluation(name => Resolve(name, frame, @object))
            {
                WorkspaceId = @object?.WorkspaceId ?? _run.Rule.WorkspaceId
            };
        }

        /// <summary>
        /// Resolves a name: a loop's variable, a <c>let</c>'s, then a root of the flow.
        /// </summary>
        private (bool, object) Resolve(string name, Frame frame, ObjectEntity @object)
        {
            for (var current = frame; current is not null; current = current.Parent)
            {
                if (current.Variable is not null && string.Equals(current.Variable, name, StringComparison.OrdinalIgnoreCase))
                {
                    return (true, current.Value is ObjectEntity item ? CoreHub.ObjectManager.GetObject(item.Id) ?? item : current.Value);
                }
            }

            if (_variables.TryGetValue(name, out var variable))
            {
                return (true, variable);
            }

            var data = _event.GetValueOrDefault("data") as AutomationMap ?? [];

            switch (name.ToLowerInvariant())
            {
                case "object":
                    return (true, @object);

                case "target":
                    return (true, frame.TargetId is Guid targetId ? CoreHub.ObjectManager.GetObject(targetId) : @object);

                case "trigger":
                    var trigger = new AutomationMap
                    {
                        ["key"] = _event.GetValueOrDefault("trigger") ?? _run.Job.Trigger,
                        ["subjects"] = _event.GetValueOrDefault("subjects") ?? new List<object>(),
                        ["occurrence"] = _event.GetValueOrDefault("occurrence"),
                        ["parameter"] = _run.Rule.TriggerParameter,
                        ["actor"] = Actor()
                    };

                    return (true, trigger);

                case "changes":
                case "transition":
                case "comment":
                case "approval":
                    return (true, data.GetValueOrDefault(name) ?? new AutomationMap());

                case "data":
                    return (true, data);

                case "actor":
                    return (true, Actor());

                case "rule":
                    return (true, new AutomationMap
                    {
                        ["id"] = _run.Rule.Id.ToString(),
                        ["name"] = _run.Rule.Name,
                        ["workspace"] = CoreHub.WorkspaceManager.GetWorkspace(_run.Rule.WorkspaceId)
                    });

                case "workspace":
                    return (true, @object is null ? null : CoreHub.WorkspaceManager.GetWorkspace(@object.WorkspaceId));
            }

            return (false, null);
        }

        /// <summary>
        /// Returns the account that caused the event, or <see langword="null"/>.
        /// </summary>
        private Identity Actor()
        {
            return Guid.TryParse(AutomationValues.ToText(_event.GetValueOrDefault("actor")), out var id) && id != Guid.Empty
                ? CoreHub.IdentityManager.GetIdentity(id)
                : null;
        }

        /// <summary>
        /// Adds an entry to the log, written with the next progress.
        /// </summary>
        private void Log(string path, int line, string kind, Guid? objectId, AutomationStepOutcome outcome, string message)
        {
            _pending.Add(new AutomationJobStep
            {
                Id = Guid.NewGuid(),
                JobId = _run.Job.Id,
                Path = Shorten(path ?? string.Empty, 256),
                Line = line,
                Kind = Shorten(kind, 64),
                ObjectId = objectId,
                Outcome = outcome,
                Message = message is null ? null : Shorten(message, 2048),
                Created = DateTime.UtcNow
            });
        }

        /// <summary>
        /// Shortens a text to a length.
        /// </summary>
        private static string Shorten(string text, int length)
        {
            return text.Length <= length ? text : text[..(length - 1)] + "…";
        }

        /// <summary>
        /// Where a block runs: the loops around it, the variable of the innermost one and the
        /// object the actions act on.
        /// </summary>
        /// <param name="Parent">The frame around, or <see langword="null"/>.</param>
        /// <param name="Prefix">The path prefix of the block's statements.</param>
        /// <param name="Variable">The loop's variable, or <see langword="null"/>.</param>
        /// <param name="Value">The loop's item.</param>
        /// <param name="TargetId">The object the actions act on, or <see langword="null"/> for the job's object.</param>
        private sealed record Frame(Frame Parent, string Prefix, string Variable, object Value, Guid? TargetId);
    }

    /// <summary>
    /// The job and what the interpreter asks the manager running it.
    /// </summary>
    internal sealed class AutomationRunContext
    {
        /// <summary>
        /// Gets the job.
        /// </summary>
        public AutomationJob Job { get; init; }

        /// <summary>
        /// Gets the rule.
        /// </summary>
        public AutomationRule Rule { get; init; }

        /// <summary>
        /// Gets the identity the rule acts as.
        /// </summary>
        public Guid ActorId { get; init; }

        /// <summary>
        /// Gets the check that the worker still holds the job.
        /// </summary>
        public Func<bool> Holds { get; init; }

        /// <summary>
        /// Gets the check that the job's object is still in the rule's scope.
        /// </summary>
        public Func<ObjectEntity, bool> InScope { get; init; }

        /// <summary>
        /// Gets the check that an object the flow acts on is within the rule's reach.
        /// </summary>
        public Func<ObjectEntity, bool> InReach { get; init; }

        /// <summary>
        /// Gets the write of the job's progress with log entries; <see langword="false"/> when
        /// the worker lost the job.
        /// </summary>
        public Func<IReadOnlyCollection<AutomationJobStep>, bool> Save { get; init; }
    }

    /// <summary>
    /// A <c>stop</c>, or a scope the job's object left, ends the job.
    /// </summary>
    /// <param name="state">The job's final state.</param>
    /// <param name="message">The message, or <see langword="null"/>.</param>
    internal sealed class AutomationStopException(AutomationJobState state, string message) : Exception(message ?? state.ToString())
    {
        /// <summary>
        /// Gets the job's final state.
        /// </summary>
        public AutomationJobState State => state;

        /// <summary>
        /// Gets the message, or <see langword="null"/>.
        /// </summary>
        public string Reason => message;
    }

    /// <summary>
    /// Another worker holds the job now; this one writes nothing more.
    /// </summary>
    internal sealed class AutomationLostException() : Exception("The job was taken over by another worker.")
    {
    }
}
