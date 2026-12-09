using System;
using DevTools.Testing;

namespace CoreLib.Tests;

// ReSharper disable AccessToModifiedClosure

[TestFixture(TestType.MainMenu)]
[TestDescription("Guaranteed subscription and invocation ordering semantics for events.")]
[TestCategory(TestCategoryNames.Utils)]
internal class Test_OrderedEvent
{
  [Test]
  [TestDescription("Handlers run in descending priority order from First to Last.")]
  private void InvokeByPriority()
  {
    OrderedEvent orderedEvent = new();
    string calls = "";

    orderedEvent.Subscribe(() => calls += "B", 1);
    orderedEvent.Subscribe(() => calls += "A", 5);
    orderedEvent.Subscribe(() => calls += "L");
    orderedEvent.Subscribe(() => calls += "F", OrderedEvent.First);

    orderedEvent.Invoke();
    Expect.AreEqual("FABL", calls);
  }

  [Test]
  [TestDescription("Handlers with equal priorities run in subscription order, and omitted priorities match Last.")]
  private void PreserveSubscriptionOrder()
  {
    OrderedEvent orderedEvent = new();
    string calls = "";

    orderedEvent += () => calls += "C";
    orderedEvent.Subscribe(() => calls += "A", 5);
    orderedEvent.Subscribe(() => calls += "D");
    orderedEvent.Subscribe(() => calls += "B", 5);
    orderedEvent.Subscribe(() => calls += "E");

    orderedEvent.Invoke();
    Expect.AreEqual("ABCDE", calls);
  }

  [Test]
  [TestDescription("Each removal drops only the last matching subscription.")]
  private void RemoveLastMatchingHandler()
  {
    OrderedEvent orderedEvent = new();
    string calls = "";
    Action repeat = () => calls += "A";
    Action other = () => calls += "B";

    orderedEvent += repeat;
    orderedEvent += other;
    orderedEvent += repeat;
    orderedEvent.Invoke();
    Expect.AreEqual("ABA", calls);

    calls = "";
    orderedEvent.Unsubscribe(repeat);
    orderedEvent.Invoke();
    Expect.AreEqual("AB", calls);

    calls = "";
    orderedEvent -= repeat;
    orderedEvent -= repeat;
    orderedEvent.Invoke();
    Expect.AreEqual("B", calls);

    calls = "";
    orderedEvent -= other;
    orderedEvent.Invoke();
    Expect.AreEqual("", calls);
  }

  [Test]
  [TestDescription("An event can be invoked with no handlers subscribed.")]
  private void InvokeWithoutHandlers()
  {
    OrderedEvent orderedEvent = new();

    Expect.DoesNotThrow(orderedEvent.Invoke);
  }

  [Test]
  [TestDescription("Null subscriptions and removals leave existing handlers intact.")]
  private void IgnoreNullHandlers()
  {
    OrderedEvent orderedEvent = new();
    int calls = 0;

    orderedEvent += () => calls++;
    orderedEvent.Subscribe(null, OrderedEvent.First);
    orderedEvent += null;
    orderedEvent.Invoke();
    Expect.AreEqual(1, calls);

    orderedEvent.Unsubscribe(null);
    orderedEvent -= null;
    orderedEvent.Invoke();

    Expect.AreEqual(2, calls);
  }

  [Test]
  [TestDescription("Removal supports individual multicast handlers and matching sequences of handlers.")]
  private void RemoveMulticastHandlers()
  {
    OrderedEvent orderedEvent = new();
    string calls = "";
    Action first = () => calls += "A";
    Action second = () => calls += "B";
    Action third = () => calls += "C";
    Action combined = first;
    combined += second;

    orderedEvent += combined;
    orderedEvent += third;
    orderedEvent.Invoke();
    Expect.AreEqual("ABC", calls);

    calls = "";
    orderedEvent -= second;
    orderedEvent.Invoke();
    Expect.AreEqual("AC", calls);

    calls = "";
    combined = first;
    combined += third;
    orderedEvent -= combined;
    orderedEvent.Invoke();
    Expect.AreEqual("", calls);
  }

  [Test]
  [TestDescription("Subscription changes made by a handler take effect on the next invocation.")]
  private void ChangeHandlersDuringInvoke()
  {
    OrderedEvent orderedEvent = new();
    string calls = "";
    Action removed = () => calls += "B";

    Action changeHandlers = null;
    changeHandlers = () =>
    {
      calls += "A";
      orderedEvent -= changeHandlers;
      orderedEvent -= removed;
      orderedEvent += () => calls += "C";
    };

    orderedEvent += removed;
    orderedEvent.Subscribe(changeHandlers, OrderedEvent.First);
    orderedEvent.Invoke();
    Expect.AreEqual("AB", calls);

    calls = "";
    orderedEvent.Invoke();
    Expect.AreEqual("C", calls);
  }

  [Test]
  [TestDescription("An exception from a handler propagates and stops the remaining handlers.")]
  private void PropagateHandlerException()
  {
    OrderedEvent orderedEvent = new();
    InvalidOperationException exception = new();
    bool called = false;

    orderedEvent += () => called = true;
    orderedEvent.Subscribe(() => throw exception, OrderedEvent.First);

    Expect.ReferencesAreEqual(exception, Expect.Throws<InvalidOperationException>(orderedEvent.Invoke));
    Expect.IsFalse(called);
  }
}

[TestFixture(TestType.MainMenu)]
[TestDescription("Priority ordering and Action semantics for single-argument events.")]
[TestCategory(TestCategoryNames.Utils)]
internal class Test_PriorityEvent_SingleArgument
{
  [Test]
  [TestDescription("Handlers receive the argument in descending priority order from First to Last.")]
  private void InvokeSingleArgumentByPriority()
  {
    OrderedEvent<string> orderedEvent = new();
    string calls = "";

    orderedEvent.Subscribe(value => calls += $"B{value}", 1);
    orderedEvent.Subscribe(value => calls += $"A{value}", 5);
    orderedEvent.Subscribe(value => calls += $"L{value}");
    orderedEvent.Subscribe(value => calls += $"F{value}", OrderedEvent.First);

    orderedEvent.Invoke("x");
    Expect.AreEqual("FxAxBxLx", calls);
  }

  [Test]
  [TestDescription("Handlers with equal priorities run in subscription order, and omitted priorities match Last.")]
  private void PreserveSubscriptionOrder()
  {
    OrderedEvent<string> orderedEvent = new();
    string calls = "";

    orderedEvent += value => calls += $"C{value}";
    orderedEvent.Subscribe(value => calls += $"A{value}", 5);
    orderedEvent.Subscribe(value => calls += $"D{value}");
    orderedEvent.Subscribe(value => calls += $"B{value}", 5);
    orderedEvent.Subscribe(value => calls += $"E{value}");

    orderedEvent.Invoke("x");
    Expect.AreEqual("AxBxCxDxEx", calls);
  }

  [Test]
  [TestDescription("Each removal drops only the last matching subscription.")]
  private void RemoveLastMatchingHandler()
  {
    OrderedEvent<string> orderedEvent = new();
    string calls = "";
    Action<string> repeat = value => calls += $"A{value}";
    Action<string> other = value => calls += $"B{value}";

    orderedEvent += repeat;
    orderedEvent += other;
    orderedEvent += repeat;
    orderedEvent.Invoke("x");
    Expect.AreEqual("AxBxAx", calls);

    calls = "";
    orderedEvent.Unsubscribe(repeat);
    orderedEvent.Invoke("x");
    Expect.AreEqual("AxBx", calls);

    calls = "";
    orderedEvent -= repeat;
    orderedEvent -= repeat;
    orderedEvent.Invoke("x");
    Expect.AreEqual("Bx", calls);

    calls = "";
    orderedEvent -= other;
    orderedEvent.Invoke("x");
    Expect.AreEqual("", calls);
  }

  [Test]
  [TestDescription("An event can be invoked with no handlers subscribed.")]
  private void InvokeWithoutHandlers()
  {
    OrderedEvent<string> orderedEvent = new();

    Expect.DoesNotThrow(() => orderedEvent.Invoke("x"));
  }

  [Test]
  [TestDescription("Null subscriptions and removals leave existing handlers intact.")]
  private void IgnoreNullHandlers()
  {
    OrderedEvent<string> orderedEvent = new();
    int calls = 0;

    orderedEvent += _ => calls++;
    orderedEvent.Subscribe(null, OrderedEvent.First);
    orderedEvent += null;
    orderedEvent.Invoke("x");
    Expect.AreEqual(1, calls);

    orderedEvent.Unsubscribe(null);
    orderedEvent -= null;
    orderedEvent.Invoke("x");

    Expect.AreEqual(2, calls);
  }

  [Test]
  [TestDescription("Removal supports individual multicast handlers and matching sequences of handlers.")]
  private void RemoveMulticastHandlers()
  {
    OrderedEvent<string> orderedEvent = new();
    string calls = "";
    Action<string> first = value => calls += $"A{value}";
    Action<string> second = value => calls += $"B{value}";
    Action<string> third = value => calls += $"C{value}";
    Action<string> combined = first;
    combined += second;

    orderedEvent += combined;
    orderedEvent += third;
    orderedEvent.Invoke("x");
    Expect.AreEqual("AxBxCx", calls);

    calls = "";
    orderedEvent -= second;
    orderedEvent.Invoke("x");
    Expect.AreEqual("AxCx", calls);

    calls = "";
    combined = first;
    combined += third;
    orderedEvent -= combined;
    orderedEvent.Invoke("x");
    Expect.AreEqual("", calls);
  }

  [Test]
  [TestDescription("Subscription changes made by a handler take effect on the next invocation.")]
  private void ChangeHandlersDuringInvoke()
  {
    OrderedEvent<string> orderedEvent = new();
    string calls = "";
    Action<string> removed = value => calls += $"B{value}";

    Action<string> changeHandlers = null;
    changeHandlers = value =>
    {
      calls += $"A{value}";
      orderedEvent -= changeHandlers;
      orderedEvent -= removed;
      orderedEvent += v => calls += $"C{v}";
    };

    orderedEvent += removed;
    orderedEvent.Subscribe(changeHandlers, OrderedEvent.First);
    orderedEvent.Invoke("x");
    Expect.AreEqual("AxBx", calls);

    calls = "";
    orderedEvent.Invoke("x");
    Expect.AreEqual("Cx", calls);
  }

  [Test]
  [TestDescription("An exception from a handler propagates and stops the remaining handlers.")]
  private void PropagateHandlerException()
  {
    OrderedEvent<string> orderedEvent = new();
    InvalidOperationException exception = new();
    bool called = false;

    orderedEvent += _ => called = true;
    orderedEvent.Subscribe(_ => throw exception, OrderedEvent.First);

    Expect.ReferencesAreEqual(exception, Expect.Throws<InvalidOperationException>(() => orderedEvent.Invoke("x")));
    Expect.IsFalse(called);
  }

  [Test]
  [TestDescription("A handler can mutate the span passed to the event.")]
  private void InvokeWithRefStructArgument()
  {
    OrderedEvent<Span<int>> orderedEvent = new();
    Span<int> values = [1];

    orderedEvent += static (span) => span[0] = 3;
    orderedEvent.Invoke(values);

    Expect.AreEqual(3, values[0]);
  }
}

[TestFixture(TestType.MainMenu)]
[TestDescription("Priority ordering and Action semantics for two-argument events.")]
[TestCategory(TestCategoryNames.Utils)]
internal class Test_PriorityEvent_TwoArguments
{
  [Test]
  [TestDescription("Handlers receive both arguments in descending priority order from First to Last.")]
  private void InvokeTwoArgumentsByPriority()
  {
    OrderedEvent<string, int> orderedEvent = new();
    string calls = "";

    orderedEvent.Subscribe((value, count) => calls += $"B{value}{count}", 1);
    orderedEvent.Subscribe((value, count) => calls += $"A{value}{count}", 5);
    orderedEvent.Subscribe((value, count) => calls += $"L{value}{count}");
    orderedEvent.Subscribe((value, count) => calls += $"F{value}{count}", OrderedEvent.First);

    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Fx7Ax7Bx7Lx7", calls);
  }

  [Test]
  [TestDescription("Handlers with equal priorities run in subscription order, and omitted priorities match Last.")]
  private void PreserveSubscriptionOrder()
  {
    OrderedEvent<string, int> orderedEvent = new();
    string calls = "";

    orderedEvent += (value, count) => calls += $"C{value}{count}";
    orderedEvent.Subscribe((value, count) => calls += $"A{value}{count}", 5);
    orderedEvent.Subscribe((value, count) => calls += $"D{value}{count}");
    orderedEvent.Subscribe((value, count) => calls += $"B{value}{count}", 5);
    orderedEvent.Subscribe((value, count) => calls += $"E{value}{count}");

    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Ax7Bx7Cx7Dx7Ex7", calls);
  }

  [Test]
  [TestDescription("Each removal drops only the last matching subscription.")]
  private void RemoveLastMatchingHandler()
  {
    OrderedEvent<string, int> orderedEvent = new();
    string calls = "";
    Action<string, int> repeat = (value, count) => calls += $"A{value}{count}";
    Action<string, int> other = (value, count) => calls += $"B{value}{count}";

    orderedEvent += repeat;
    orderedEvent += other;
    orderedEvent += repeat;
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Ax7Bx7Ax7", calls);

    calls = "";
    orderedEvent.Unsubscribe(repeat);
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Ax7Bx7", calls);

    calls = "";
    orderedEvent -= repeat;
    orderedEvent -= repeat;
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Bx7", calls);

    calls = "";
    orderedEvent -= other;
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("", calls);
  }

  [Test]
  [TestDescription("An event can be invoked with no handlers subscribed.")]
  private void InvokeWithoutHandlers()
  {
    OrderedEvent<string, int> orderedEvent = new();

    Expect.DoesNotThrow(() => orderedEvent.Invoke("x", 7));
  }

  [Test]
  [TestDescription("Null subscriptions and removals leave existing handlers intact.")]
  private void IgnoreNullHandlers()
  {
    OrderedEvent<string, int> orderedEvent = new();
    int calls = 0;

    orderedEvent += (_, _) => calls++;
    orderedEvent.Subscribe(null, OrderedEvent.First);
    orderedEvent += null;
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual(1, calls);

    orderedEvent.Unsubscribe(null);
    orderedEvent -= null;
    orderedEvent.Invoke("x", 7);

    Expect.AreEqual(2, calls);
  }

  [Test]
  [TestDescription("Removal supports individual multicast handlers and matching sequences of handlers.")]
  private void RemoveMulticastHandlers()
  {
    OrderedEvent<string, int> orderedEvent = new();
    string calls = "";
    Action<string, int> first = (value, count) => calls += $"A{value}{count}";
    Action<string, int> second = (value, count) => calls += $"B{value}{count}";
    Action<string, int> third = (value, count) => calls += $"C{value}{count}";
    Action<string, int> combined = first;
    combined += second;

    orderedEvent += combined;
    orderedEvent += third;
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Ax7Bx7Cx7", calls);

    calls = "";
    orderedEvent -= second;
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Ax7Cx7", calls);

    calls = "";
    combined = first;
    combined += third;
    orderedEvent -= combined;
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("", calls);
  }

  [Test]
  [TestDescription("Subscription changes made by a handler take effect on the next invocation.")]
  private void ChangeHandlersDuringInvoke()
  {
    OrderedEvent<string, int> orderedEvent = new();
    string calls = "";
    Action<string, int> removed = (value, count) => calls += $"B{value}{count}";

    Action<string, int> changeHandlers = null;
    changeHandlers = (value, count) =>
    {
      calls += $"A{value}{count}";
      orderedEvent -= changeHandlers;
      orderedEvent -= removed;
      orderedEvent += (v, c) => calls += $"C{v}{c}";
    };

    orderedEvent += removed;
    orderedEvent.Subscribe(changeHandlers, OrderedEvent.First);
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Ax7Bx7", calls);

    calls = "";
    orderedEvent.Invoke("x", 7);
    Expect.AreEqual("Cx7", calls);
  }

  [Test]
  [TestDescription("An exception from a handler propagates and stops the remaining handlers.")]
  private void PropagateHandlerException()
  {
    OrderedEvent<string, int> orderedEvent = new();
    InvalidOperationException exception = new();
    bool called = false;

    orderedEvent += (_, _) => called = true;
    orderedEvent.Subscribe((_, _) => throw exception, OrderedEvent.First);

    Expect.ReferencesAreEqual(exception, Expect.Throws<InvalidOperationException>(() => orderedEvent.Invoke("x", 7)));
    Expect.IsFalse(called);
  }

  [Test]
  [TestDescription("A handler can read and write through the spans passed to the event.")]
  private void InvokeWithRefStructArguments()
  {
    OrderedEvent<ReadOnlySpan<int>, Span<int>> orderedEvent = new();
    ReadOnlySpan<int> source = [3];
    Span<int> destination = [1];

    orderedEvent += static (source, destination) => destination[0] = source[0];
    orderedEvent.Invoke(source, destination);

    Expect.AreEqual(3, destination[0]);
  }
}