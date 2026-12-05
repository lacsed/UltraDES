namespace UltraDES
{
    /// <summary>
    /// The SVG / CSS color keywords, which are the color names recognized by Graphviz (<c>X11</c> and <c>SVG</c> color
    /// schemes share these names) and used by the formatted drawing methods of
    /// <see cref="DeterministicFiniteAutomaton"/> (<c>ToFormattedDotCode</c> and <c>ShowFormattedAutomaton</c>) to color
    /// states and transitions.
    /// </summary>
    /// <remarks>
    /// The members are lower case on purpose so that <c>ToString()</c> yields the keyword that is written directly into
    /// the generated DOT code. The hexadecimal values documented on each member are the sRGB values defined by the
    /// W3C: "Scalable Vector Graphics (SVG) 1.1 (Second Edition)", section 4.4 "Recognized color keyword names"
    /// (W3C Recommendation, 16 August 2011), and Graphviz documentation, "Color Names".
    /// </remarks>
    public enum SVGColors
    {
        /// <summary>The SVG color keyword <c>aliceblue</c> (<c>#F0F8FF</c>).</summary>
        aliceblue,
        /// <summary>The SVG color keyword <c>antiquewhite</c> (<c>#FAEBD7</c>).</summary>
        antiquewhite,
        /// <summary>The SVG color keyword <c>aqua</c> (<c>#00FFFF</c>).</summary>
        aqua,
        /// <summary>The SVG color keyword <c>aquamarine</c> (<c>#7FFFD4</c>).</summary>
        aquamarine,
        /// <summary>The SVG color keyword <c>azure</c> (<c>#F0FFFF</c>).</summary>
        azure,
        /// <summary>The SVG color keyword <c>beige</c> (<c>#F5F5DC</c>).</summary>
        beige,
        /// <summary>The SVG color keyword <c>bisque</c> (<c>#FFE4C4</c>).</summary>
        bisque,
        /// <summary>The SVG color keyword <c>black</c> (<c>#000000</c>).</summary>
        black,
        /// <summary>The SVG color keyword <c>blanchedalmond</c> (<c>#FFEBCD</c>).</summary>
        blanchedalmond,
        /// <summary>The SVG color keyword <c>blue</c> (<c>#0000FF</c>).</summary>
        blue,
        /// <summary>The SVG color keyword <c>blueviolet</c> (<c>#8A2BE2</c>).</summary>
        blueviolet,
        /// <summary>The SVG color keyword <c>brown</c> (<c>#A52A2A</c>).</summary>
        brown,
        /// <summary>The SVG color keyword <c>burlywood</c> (<c>#DEB887</c>).</summary>
        burlywood,
        /// <summary>The SVG color keyword <c>cadetblue</c> (<c>#5F9EA0</c>).</summary>
        cadetblue,
        /// <summary>The SVG color keyword <c>chartreuse</c> (<c>#7FFF00</c>).</summary>
        chartreuse,
        /// <summary>The SVG color keyword <c>chocolate</c> (<c>#D2691E</c>).</summary>
        chocolate,
        /// <summary>The SVG color keyword <c>coral</c> (<c>#FF7F50</c>).</summary>
        coral,
        /// <summary>The SVG color keyword <c>cornflowerblue</c> (<c>#6495ED</c>).</summary>
        cornflowerblue,
        /// <summary>The SVG color keyword <c>cornsilk</c> (<c>#FFF8DC</c>).</summary>
        cornsilk,
        /// <summary>The SVG color keyword <c>crimson</c> (<c>#DC143C</c>).</summary>
        crimson,
        /// <summary>The SVG color keyword <c>cyan</c> (<c>#00FFFF</c>).</summary>
        cyan,
        /// <summary>The SVG color keyword <c>darkblue</c> (<c>#00008B</c>).</summary>
        darkblue,
        /// <summary>The SVG color keyword <c>darkcyan</c> (<c>#008B8B</c>).</summary>
        darkcyan,
        /// <summary>The SVG color keyword <c>darkgoldenrod</c> (<c>#B8860B</c>).</summary>
        darkgoldenrod,
        /// <summary>The SVG color keyword <c>darkgray</c> (<c>#A9A9A9</c>).</summary>
        darkgray,
        /// <summary>The SVG color keyword <c>darkgreen</c> (<c>#006400</c>).</summary>
        darkgreen,
        /// <summary>The SVG color keyword <c>darkgrey</c> (<c>#A9A9A9</c>).</summary>
        darkgrey,
        /// <summary>The SVG color keyword <c>darkkhaki</c> (<c>#BDB76B</c>).</summary>
        darkkhaki,
        /// <summary>The SVG color keyword <c>darkmagenta</c> (<c>#8B008B</c>).</summary>
        darkmagenta,
        /// <summary>The SVG color keyword <c>darkolivegreen</c> (<c>#556B2F</c>).</summary>
        darkolivegreen,
        /// <summary>The SVG color keyword <c>darkorange</c> (<c>#FF8C00</c>).</summary>
        darkorange,
        /// <summary>The SVG color keyword <c>darkorchid</c> (<c>#9932CC</c>).</summary>
        darkorchid,
        /// <summary>The SVG color keyword <c>darkred</c> (<c>#8B0000</c>).</summary>
        darkred,
        /// <summary>The SVG color keyword <c>darksalmon</c> (<c>#E9967A</c>).</summary>
        darksalmon,
        /// <summary>The SVG color keyword <c>darkseagreen</c> (<c>#8FBC8F</c>).</summary>
        darkseagreen,
        /// <summary>The SVG color keyword <c>darkslateblue</c> (<c>#483D8B</c>).</summary>
        darkslateblue,
        /// <summary>The SVG color keyword <c>darkslategray</c> (<c>#2F4F4F</c>).</summary>
        darkslategray,
        /// <summary>The SVG color keyword <c>darkslategrey</c> (<c>#2F4F4F</c>).</summary>
        darkslategrey,
        /// <summary>The SVG color keyword <c>darkturquoise</c> (<c>#00CED1</c>).</summary>
        darkturquoise,
        /// <summary>The SVG color keyword <c>darkviolet</c> (<c>#9400D3</c>).</summary>
        darkviolet,
        /// <summary>The SVG color keyword <c>deeppink</c> (<c>#FF1493</c>).</summary>
        deeppink,
        /// <summary>The SVG color keyword <c>deepskyblue</c> (<c>#00BFFF</c>).</summary>
        deepskyblue,
        /// <summary>The SVG color keyword <c>dimgray</c> (<c>#696969</c>).</summary>
        dimgray,
        /// <summary>The SVG color keyword <c>dimgrey</c> (<c>#696969</c>).</summary>
        dimgrey,
        /// <summary>The SVG color keyword <c>dodgerblue</c> (<c>#1E90FF</c>).</summary>
        dodgerblue,
        /// <summary>The SVG color keyword <c>firebrick</c> (<c>#B22222</c>).</summary>
        firebrick,
        /// <summary>The SVG color keyword <c>floralwhite</c> (<c>#FFFAF0</c>).</summary>
        floralwhite,
        /// <summary>The SVG color keyword <c>forestgreen</c> (<c>#228B22</c>).</summary>
        forestgreen,
        /// <summary>The SVG color keyword <c>fuchsia</c> (<c>#FF00FF</c>).</summary>
        fuchsia,
        /// <summary>The SVG color keyword <c>gainsboro</c> (<c>#DCDCDC</c>).</summary>
        gainsboro,
        /// <summary>The SVG color keyword <c>ghostwhite</c> (<c>#F8F8FF</c>).</summary>
        ghostwhite,
        /// <summary>The SVG color keyword <c>gold</c> (<c>#FFD700</c>).</summary>
        gold,
        /// <summary>The SVG color keyword <c>goldenrod</c> (<c>#DAA520</c>).</summary>
        goldenrod,
        /// <summary>The SVG color keyword <c>gray</c> (<c>#808080</c>).</summary>
        gray,
        /// <summary>The SVG color keyword <c>green</c> (<c>#008000</c>).</summary>
        green,
        /// <summary>The SVG color keyword <c>greenyellow</c> (<c>#ADFF2F</c>).</summary>
        greenyellow,
        /// <summary>The SVG color keyword <c>grey</c> (<c>#808080</c>).</summary>
        grey,
        /// <summary>The SVG color keyword <c>honeydew</c> (<c>#F0FFF0</c>).</summary>
        honeydew,
        /// <summary>The SVG color keyword <c>hotpink</c> (<c>#FF69B4</c>).</summary>
        hotpink,
        /// <summary>The SVG color keyword <c>indianred</c> (<c>#CD5C5C</c>).</summary>
        indianred,
        /// <summary>The SVG color keyword <c>indigo</c> (<c>#4B0082</c>).</summary>
        indigo,
        /// <summary>The SVG color keyword <c>ivory</c> (<c>#FFFFF0</c>).</summary>
        ivory,
        /// <summary>The SVG color keyword <c>khaki</c> (<c>#F0E68C</c>).</summary>
        khaki,
        /// <summary>The SVG color keyword <c>lavender</c> (<c>#E6E6FA</c>).</summary>
        lavender,
        /// <summary>The SVG color keyword <c>lavenderblush</c> (<c>#FFF0F5</c>).</summary>
        lavenderblush,
        /// <summary>The SVG color keyword <c>lawngreen</c> (<c>#7CFC00</c>).</summary>
        lawngreen,
        /// <summary>The SVG color keyword <c>lemonchiffon</c> (<c>#FFFACD</c>).</summary>
        lemonchiffon,
        /// <summary>The SVG color keyword <c>lightblue</c> (<c>#ADD8E6</c>).</summary>
        lightblue,
        /// <summary>The SVG color keyword <c>lightcoral</c> (<c>#F08080</c>).</summary>
        lightcoral,
        /// <summary>The SVG color keyword <c>lightcyan</c> (<c>#E0FFFF</c>).</summary>
        lightcyan,
        /// <summary>The SVG color keyword <c>lightgoldenrodyellow</c> (<c>#FAFAD2</c>).</summary>
        lightgoldenrodyellow,
        /// <summary>The SVG color keyword <c>lightgray</c> (<c>#D3D3D3</c>).</summary>
        lightgray,
        /// <summary>The SVG color keyword <c>lightgreen</c> (<c>#90EE90</c>).</summary>
        lightgreen,
        /// <summary>The SVG color keyword <c>lightgrey</c> (<c>#D3D3D3</c>).</summary>
        lightgrey,
        /// <summary>The SVG color keyword <c>lightpink</c> (<c>#FFB6C1</c>).</summary>
        lightpink,
        /// <summary>The SVG color keyword <c>lightsalmon</c> (<c>#FFA07A</c>).</summary>
        lightsalmon,
        /// <summary>The SVG color keyword <c>lightseagreen</c> (<c>#20B2AA</c>).</summary>
        lightseagreen,
        /// <summary>The SVG color keyword <c>lightskyblue</c> (<c>#87CEFA</c>).</summary>
        lightskyblue,
        /// <summary>The SVG color keyword <c>lightslategray</c> (<c>#778899</c>).</summary>
        lightslategray,
        /// <summary>The SVG color keyword <c>lightslategrey</c> (<c>#778899</c>).</summary>
        lightslategrey,
        /// <summary>The SVG color keyword <c>lightsteelblue</c> (<c>#B0C4DE</c>).</summary>
        lightsteelblue,
        /// <summary>The SVG color keyword <c>lightyellow</c> (<c>#FFFFE0</c>).</summary>
        lightyellow,
        /// <summary>The SVG color keyword <c>lime</c> (<c>#00FF00</c>).</summary>
        lime,
        /// <summary>The SVG color keyword <c>limegreen</c> (<c>#32CD32</c>).</summary>
        limegreen,
        /// <summary>The SVG color keyword <c>linen</c> (<c>#FAF0E6</c>).</summary>
        linen,
        /// <summary>The SVG color keyword <c>magenta</c> (<c>#FF00FF</c>).</summary>
        magenta,
        /// <summary>The SVG color keyword <c>maroon</c> (<c>#800000</c>).</summary>
        maroon,
        /// <summary>The SVG color keyword <c>mediumaquamarine</c> (<c>#66CDAA</c>).</summary>
        mediumaquamarine,
        /// <summary>The SVG color keyword <c>mediumblue</c> (<c>#0000CD</c>).</summary>
        mediumblue,
        /// <summary>The SVG color keyword <c>mediumorchid</c> (<c>#BA55D3</c>).</summary>
        mediumorchid,
        /// <summary>The SVG color keyword <c>mediumpurple</c> (<c>#9370DB</c>).</summary>
        mediumpurple,
        /// <summary>The SVG color keyword <c>mediumseagreen</c> (<c>#3CB371</c>).</summary>
        mediumseagreen,
        /// <summary>The SVG color keyword <c>mediumslateblue</c> (<c>#7B68EE</c>).</summary>
        mediumslateblue,
        /// <summary>The SVG color keyword <c>mediumspringgreen</c> (<c>#00FA9A</c>).</summary>
        mediumspringgreen,
        /// <summary>The SVG color keyword <c>mediumturquoise</c> (<c>#48D1CC</c>).</summary>
        mediumturquoise,
        /// <summary>The SVG color keyword <c>mediumvioletred</c> (<c>#C71585</c>).</summary>
        mediumvioletred,
        /// <summary>The SVG color keyword <c>midnightblue</c> (<c>#191970</c>).</summary>
        midnightblue,
        /// <summary>The SVG color keyword <c>mintcream</c> (<c>#F5FFFA</c>).</summary>
        mintcream,
        /// <summary>The SVG color keyword <c>mistyrose</c> (<c>#FFE4E1</c>).</summary>
        mistyrose,
        /// <summary>The SVG color keyword <c>moccasin</c> (<c>#FFE4B5</c>).</summary>
        moccasin,
        /// <summary>The SVG color keyword <c>navajowhite</c> (<c>#FFDEAD</c>).</summary>
        navajowhite,
        /// <summary>The SVG color keyword <c>navy</c> (<c>#000080</c>).</summary>
        navy,
        /// <summary>The SVG color keyword <c>oldlace</c> (<c>#FDF5E6</c>).</summary>
        oldlace,
        /// <summary>The SVG color keyword <c>olive</c> (<c>#808000</c>).</summary>
        olive,
        /// <summary>The SVG color keyword <c>olivedrab</c> (<c>#6B8E23</c>).</summary>
        olivedrab,
        /// <summary>The SVG color keyword <c>orange</c> (<c>#FFA500</c>).</summary>
        orange,
        /// <summary>The SVG color keyword <c>orangered</c> (<c>#FF4500</c>).</summary>
        orangered,
        /// <summary>The SVG color keyword <c>orchid</c> (<c>#DA70D6</c>).</summary>
        orchid,
        /// <summary>The SVG color keyword <c>palegoldenrod</c> (<c>#EEE8AA</c>).</summary>
        palegoldenrod,
        /// <summary>The SVG color keyword <c>palegreen</c> (<c>#98FB98</c>).</summary>
        palegreen,
        /// <summary>The SVG color keyword <c>paleturquoise</c> (<c>#AFEEEE</c>).</summary>
        paleturquoise,
        /// <summary>The SVG color keyword <c>palevioletred</c> (<c>#DB7093</c>).</summary>
        palevioletred,
        /// <summary>The SVG color keyword <c>papayawhip</c> (<c>#FFEFD5</c>).</summary>
        papayawhip,
        /// <summary>The SVG color keyword <c>peachpuff</c> (<c>#FFDAB9</c>).</summary>
        peachpuff,
        /// <summary>The SVG color keyword <c>peru</c> (<c>#CD853F</c>).</summary>
        peru,
        /// <summary>The SVG color keyword <c>pink</c> (<c>#FFC0CB</c>).</summary>
        pink,
        /// <summary>The SVG color keyword <c>plum</c> (<c>#DDA0DD</c>).</summary>
        plum,
        /// <summary>The SVG color keyword <c>powderblue</c> (<c>#B0E0E6</c>).</summary>
        powderblue,
        /// <summary>The SVG color keyword <c>purple</c> (<c>#800080</c>).</summary>
        purple,
        /// <summary>The SVG color keyword <c>red</c> (<c>#FF0000</c>).</summary>
        red,
        /// <summary>The SVG color keyword <c>rosybrown</c> (<c>#BC8F8F</c>).</summary>
        rosybrown,
        /// <summary>The SVG color keyword <c>royalblue</c> (<c>#4169E1</c>).</summary>
        royalblue,
        /// <summary>The SVG color keyword <c>saddlebrown</c> (<c>#8B4513</c>).</summary>
        saddlebrown,
        /// <summary>The SVG color keyword <c>salmon</c> (<c>#FA8072</c>).</summary>
        salmon,
        /// <summary>The SVG color keyword <c>sandybrown</c> (<c>#F4A460</c>).</summary>
        sandybrown,
        /// <summary>The SVG color keyword <c>seagreen</c> (<c>#2E8B57</c>).</summary>
        seagreen,
        /// <summary>The SVG color keyword <c>seashell</c> (<c>#FFF5EE</c>).</summary>
        seashell,
        /// <summary>The SVG color keyword <c>sienna</c> (<c>#A0522D</c>).</summary>
        sienna,
        /// <summary>The SVG color keyword <c>silver</c> (<c>#C0C0C0</c>).</summary>
        silver,
        /// <summary>The SVG color keyword <c>skyblue</c> (<c>#87CEEB</c>).</summary>
        skyblue,
        /// <summary>The SVG color keyword <c>slateblue</c> (<c>#6A5ACD</c>).</summary>
        slateblue,
        /// <summary>The SVG color keyword <c>slategray</c> (<c>#708090</c>).</summary>
        slategray,
        /// <summary>The SVG color keyword <c>slategrey</c> (<c>#708090</c>).</summary>
        slategrey,
        /// <summary>The SVG color keyword <c>snow</c> (<c>#FFFAFA</c>).</summary>
        snow,
        /// <summary>The SVG color keyword <c>springgreen</c> (<c>#00FF7F</c>).</summary>
        springgreen,
        /// <summary>The SVG color keyword <c>steelblue</c> (<c>#4682B4</c>).</summary>
        steelblue,
        /// <summary>The SVG color keyword <c>tan</c> (<c>#D2B48C</c>).</summary>
        tan,
        /// <summary>The SVG color keyword <c>teal</c> (<c>#008080</c>).</summary>
        teal,
        /// <summary>The SVG color keyword <c>thistle</c> (<c>#D8BFD8</c>).</summary>
        thistle,
        /// <summary>The SVG color keyword <c>tomato</c> (<c>#FF6347</c>).</summary>
        tomato,
        /// <summary>The SVG color keyword <c>turquoise</c> (<c>#40E0D0</c>).</summary>
        turquoise,
        /// <summary>The SVG color keyword <c>violet</c> (<c>#EE82EE</c>).</summary>
        violet,
        /// <summary>The SVG color keyword <c>wheat</c> (<c>#F5DEB3</c>).</summary>
        wheat,
        /// <summary>The SVG color keyword <c>white</c> (<c>#FFFFFF</c>).</summary>
        white,
        /// <summary>The SVG color keyword <c>whitesmoke</c> (<c>#F5F5F5</c>).</summary>
        whitesmoke,
        /// <summary>The SVG color keyword <c>yellow</c> (<c>#FFFF00</c>).</summary>
        yellow,
        /// <summary>The SVG color keyword <c>yellowgreen</c> (<c>#9ACD32</c>).</summary>
        yellowgreen
    }
}
