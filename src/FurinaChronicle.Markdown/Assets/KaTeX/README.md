# KaTeX 0.19.1

The minified JavaScript, CSS, and WOFF2 fonts are unmodified files from the
distribution directory of the [KaTeX npm package](https://www.npmjs.com/package/katex/v/0.19.1).
The code's MIT license is from the root of that package. The distributed fonts
declare the SIL Open Font License 1.1 and the copyright notices reproduced
in FONT-LICENSE.txt.

To refresh the assets, download the pinned package with npm pack katex@0.19.1
and verify its npm integrity before extracting the files.

    sha512-jG8uKntjSEcm2EpQOh0XturpPuuC9r3Sq5HLHdsFdWZT27E672SF19QEi+of0/YeOy15lDgRhKvr5614uRrEfA==

The C# host embeds the WOFF2 fonts directly into the stylesheet and removes the
older WOFF and TTF fallback URLs at runtime. The distribution files here retain
their original bytes.
