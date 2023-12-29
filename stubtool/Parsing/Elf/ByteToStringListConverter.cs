using System;
using System.Collections.Generic;
using System.Text;

public class ByteToStringListConverter
{
    public static List<string> ConvertByteToStringList(byte[] byteArray)
    {
        List<string> stringList = new List<string>();
        int start = 0; // Start index for the current string

        for (int i = 0; i < byteArray.Length; i++)
        {
            if (byteArray[i] == 0) // Null terminator found
            {
                int length = i - start;
                if (length > 0)
                {
                    string currentString = Encoding.UTF8.GetString(byteArray, start, length);
                    stringList.Add(currentString);
                }
                start = i + 1; // Set start index for the next string
            }
        }

        return stringList;
    }
}