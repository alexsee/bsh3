// Copyright 2022 Alexander Seeliger
//
// Licensed under the Apache License, Version 2.0 (the "License")
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System;
using System.Collections;
using System.Windows.Forms;

namespace Brightbits.BSH.Controls.UI
{
    public class ListViewColumnSorter : IComparer
    {
        private readonly CaseInsensitiveComparer comparer = new CaseInsensitiveComparer();

        public ListViewColumnSorter()
        {
            SortColumn = 0;

            Order = SortOrder.None;
        }

        public int Compare(object x, object y)
        {
            int compareResult;
            ListViewItem listviewX, listviewY;

            listviewX = (ListViewItem)x;
            listviewY = (ListViewItem)y;

            try
            {
                if (listviewX.SubItems.Count <= SortColumn || listviewY.SubItems.Count <= SortColumn)
                {
                    return 0;
                }

                var valueX = SortColumn == 0 ? listviewX.Text : listviewX.SubItems[SortColumn].Tag;
                var valueY = SortColumn == 0 ? listviewY.Text : listviewY.SubItems[SortColumn].Tag;

                // Folders and files have different value types in the same column.
                compareResult = valueX != null && valueX.GetType() == valueY?.GetType()
                    ? comparer.Compare(valueX, valueY)
                    : 0;
            }
            catch
            {
                compareResult = 0;
            }

            if (Order == SortOrder.Ascending)
            {
                return compareResult;
            }
            else if (Order == SortOrder.Descending)
            {
                return -compareResult;
            }
            else
            {
                return 0;
            }
        }

        public int SortColumn
        {
            set; get;
        }

        public SortOrder Order
        {
            set; get;
        }

    }
}