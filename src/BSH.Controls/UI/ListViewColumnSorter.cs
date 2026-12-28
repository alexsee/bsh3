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
        private readonly IComparer dateTimeComparer = new DateTimeComparer();
        private readonly IComparer stringComparer = new CaseInsensitiveComparer();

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

                if (SortColumn == 0)
                {
                    compareResult = stringComparer.Compare(listviewX.Text, listviewY.Text);
                }
                else if (listviewX.SubItems[SortColumn].Tag is DateTime &&
                    listviewY.SubItems[SortColumn].Tag is DateTime)
                {
                    compareResult = dateTimeComparer.Compare(listviewX.SubItems[SortColumn].Tag, listviewY.SubItems[SortColumn].Tag);
                }
                else if (listviewX.SubItems[SortColumn].Tag is string &&
                    listviewY.SubItems[SortColumn].Tag is string)
                {
                    compareResult = stringComparer.Compare(listviewX.SubItems[SortColumn].Tag, listviewY.SubItems[SortColumn].Tag);
                }
                else if (listviewX.SubItems[SortColumn].Tag is double &&
                    listviewY.SubItems[SortColumn].Tag is double)
                {
                    compareResult = ((double)listviewX.SubItems[SortColumn].Tag).CompareTo((double)listviewY.SubItems[SortColumn].Tag);
                }
                else
                {
                    compareResult = 0;
                }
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