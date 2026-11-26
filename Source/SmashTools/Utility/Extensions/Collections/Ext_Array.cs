using System;

namespace SmashTools;

/// <summary>
/// Provides extension methods for Array.
/// </summary>
public static class Ext_Array
{
  /// <summary>
  /// Assigns <paramref name="value"/> to every element in <paramref name="array"/>.
  /// </summary>
  /// <typeparam name="T">The type of elements in the array.</typeparam>
  /// <param name="array">The array whose elements to populate.</param>
  /// <param name="value">The value to assign to each element.</param>
  /// <returns>The populated <paramref name="array"/>.</returns>
  /// <remarks>For reference types, every element receives the same reference.</remarks>
  public static T[] Populate<T>(this T[] array, T value)
  {
    for (int i = 0; i < array.Length; ++i)
      array[i] = value;
    return array;
  }

  /// <summary>
  /// Creates a new <typeparamref name="T"/> for each element in <paramref name="array"/>.
  /// </summary>
  /// <typeparam name="T">The type of elements in the array.</typeparam>
  /// <param name="array">The array whose elements to populate.</param>
  /// <returns>The populated <paramref name="array"/>.</returns>
  public static T[] PopulateNew<T>(this T[] array) where T : new()
  {
    for (int i = 0; i < array.Length; ++i)
      array[i] = new T();
    return array;
  }

  /// <summary>
  /// Calls <paramref name="valueGetter"/> once for each element and assigns its result to that element.
  /// Use this overload to initialize each slot independently, such as when populating an array of lists.
  /// </summary>
  /// <typeparam name="T">The type of elements in the array.</typeparam>
  /// <param name="array">The array whose elements to populate.</param>
  /// <param name="valueGetter">A function that supplies the value for each element.</param>
  /// <returns>The populated <paramref name="array"/>.</returns>
  public static T[] Populate<T>(this T[] array, Func<T> valueGetter)
  {
    for (int i = 0; i < array.Length; ++i)
      array[i] = valueGetter();
    return array;
  }
}
