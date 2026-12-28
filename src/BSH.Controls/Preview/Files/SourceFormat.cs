#region Copyright © 2001-2003 Jean-Claude Manoli [jc@manoli.net]
/*
 * This software is provided 'as-is', without any express or implied warranty.
 * In no event will the author(s) be held liable for any damages arising from
 * the use of this software.
 * 
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 * 
 *   1. The origin of this software must not be misrepresented; you must not
 *      claim that you wrote the original software. If you use this software
 *      in a product, an acknowledgment in the product documentation would be
 *      appreciated but is not required.
 * 
 *   2. Altered source versions must be plainly marked as such, and must not
 *      be misrepresented as being the original software.
 * 
 *   3. This notice may not be removed or altered from any source distribution.
 */
#endregion

// Altered for Backup Service Home: removed the unused private sub-code mode,
// line numbers, alternating line background and configurable tab width.

using System.Text;
using System.Text.RegularExpressions;

namespace Manoli.Utils.CSharpFormat
{
    /// <summary>
    ///	Provides a base implementation for all code formatters.
    /// </summary>
    public abstract class SourceFormat
    {
        private const int TabSpaces = 4;

        /// <summary>
        /// Transforms a source code string to HTML 4.01.
        /// </summary>
        /// <returns>A string containing the HTML formatted code.</returns>
        public string FormatCode(string source)
        {
            //replace special characters
            StringBuilder sb = new(source);

            sb.Replace("&", "&amp;");
            sb.Replace("<", "&lt;");
            sb.Replace(">", "&gt;");
            sb.Replace("\t", new string(' ', TabSpaces));

            //color the code
            source = CodeRegex.Replace(sb.ToString(), new MatchEvaluator(this.MatchEval));

            //have to use a <pre> because IE below ver 6 does not understand
            //the "white-space: pre" CSS value
            return "<pre class=\"csharpcode\">\n" + source + "</pre>";
        }

        /// <summary>
        /// The regular expression used to capture language tokens.
        /// </summary>
        protected Regex CodeRegex
        {
            get; set;
        }

        /// <summary>
        /// Called to evaluate the HTML fragment corresponding to each 
        /// matching token in the code.
        /// </summary>
        /// <param name="match">The <see cref="Match"/> resulting from a 
        /// single regular expression match.</param>
        /// <returns>A string containing the HTML code fragment.</returns>
        protected abstract string MatchEval(Match match);
    }
}
