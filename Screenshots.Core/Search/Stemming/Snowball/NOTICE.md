# Snowball (generated C# stemmers)

These files are the official C# output of the Snowball project, version **3.2.0**, taken from
https://snowballstem.org/dist/libstemmer_csharp-3.2.0.tar.gz (SHA-256 of the tarball:
`0a4b7a7cda92a82401c8d9e5b8769cd5f1469ab0f3dc57bc02173c98c544c74c`). Project page: https://snowballstem.org/

Files taken from `libstemmer_csharp-3.2.0/csharp/Snowball/`:

- `Among.cs`, `Stemmer.cs` (the runtime)
- `Algorithms/ukrainianStemmer.generated.cs`, `russianStemmer.generated.cs`, `englishStemmer.generated.cs`

Only one change was made: the six type declarations were `public` and are now `internal`, so the
Snowball types are not part of the public API of `Screenshots.Core`. The command (run in this folder):

```
sed -i -E 's/^([[:space:]]*)public ((sealed |abstract |partial )?class )/\1internal \2/' Among.cs Stemmer.cs *.generated.cs
```

A diff against the tarball shows these six lines and nothing else. To update to a newer Snowball,
copy the same five files again and run the same command.

`.editorconfig` in this folder marks the code as generated, so the compiler does not apply this
project's nullable setting to it and analyzers skip it. Do not edit these files by hand.

## License (the tarball's `COPYING`, BSD-3-Clause)

    Copyright (c) 2001, Dr Martin Porter
    Copyright (c) 2004,2005, Richard Boulton
    Copyright (c) 2013, Yoshiki Shibukawa
    Copyright (c) 2006-2025, Olly Betts
    All rights reserved.
    
    Redistribution and use in source and binary forms, with or without
    modification, are permitted provided that the following conditions
    are met:
    
      1. Redistributions of source code must retain the above copyright notice,
         this list of conditions and the following disclaimer.
      2. Redistributions in binary form must reproduce the above copyright notice,
         this list of conditions and the following disclaimer in the documentation
         and/or other materials provided with the distribution.
      3. Neither the name of the Snowball project nor the names of its contributors
         may be used to endorse or promote products derived from this software
         without specific prior written permission.
    
    THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
    ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
    WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
    DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR
    ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
    (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
    LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
    ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
    (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
    SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
